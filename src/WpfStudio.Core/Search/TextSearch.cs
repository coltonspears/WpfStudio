using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Search;

/// <summary>A match within a line: where it starts in the line, and how long it is.</summary>
public readonly record struct LineSpan(int Start, int Length);

/// <summary>
/// A line with one or more matches. <paramref name="LineStart"/> is the offset of the line in the file's text, so a match's
/// offset in the file is <c>LineStart + span.Start</c>. <paramref name="Text"/> is the line without its line break.
/// </summary>
public sealed record LineMatch(string Path, int Line, int LineStart, string Text, IReadOnlyList<LineSpan> Spans)
{
    public LineSpan First => Spans[0];
}

/// <summary>
/// The lines of one file that match, and a hash of the text they were found in, so that a later replace can tell the file
/// changed since and leave it alone.
/// </summary>
public sealed record FileMatches(string Path, string TextHash, IReadOnlyList<LineMatch> Lines)
{
    public int MatchCount => Lines.Sum(line => line.Spans.Count);
}

/// <summary>How a search ended: what it looked at, what it left out and why, and whether it stopped at its limit.</summary>
public sealed record TextSearchSummary(int FilesSearched, int Lines, int Matches, bool LimitReached, int SkippedLarge, int SkippedBinary, int Unreadable, TimeSpan Elapsed);

/// <summary>
/// Find in workspace's search over files. Files are read and matched on several threads at once, and their results are
/// handed out in batches as they finish, in the order of the files' paths, so the list grows from the top and never
/// reorders. Every match on a line is found. Binary files and files over <see cref="MaximumFileLength"/> are skipped.
/// </summary>
public static class TextSearch
{
    /// <summary>Files larger than this are not searched: they are data, not source, and would hold up every search.</summary>
    public const long MaximumFileLength = 4 * 1024 * 1024;
    private static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(60);

    /// <summary>The hash a replace compares against to see that a file still holds the text that was searched.</summary>
    public static string HashOf(string text) => DocumentStore.Hash(Encoding.UTF8.GetBytes(text));

    /// <summary>
    /// The lines of <paramref name="text"/> that match, with every match on each, at most <paramref name="limit"/> lines.
    /// A line is matched on its own, without its line break, so <c>^</c> and <c>$</c> mean its start and end.
    /// </summary>
    public static List<LineMatch> FindIn(string path, string text, Regex pattern, int limit = int.MaxValue)
    {
        var found = new List<LineMatch>();
        int start = 0, number = 0;
        List<LineSpan>? spans = null;
        while (start <= text.Length && found.Count < limit)
        {
            number++;
            int end = text.IndexOf('\n', start);
            int next = end < 0 ? text.Length + 1 : end + 1;
            if (end < 0) end = text.Length;
            int length = end - start;
            if (length > 0 && text[end - 1] == '\r') length--;
            var line = text.AsSpan(start, length);
            try
            {
                foreach (var match in pattern.EnumerateMatches(line))
                    if (match.Length > 0) (spans ??= []).Add(new(match.Index, match.Length));
            }
            // An expression that cannot finish on this file's lines will not on the next one either.
            catch (RegexMatchTimeoutException)
            {
                break;
            }
            if (spans is { Count: > 0 })
            {
                found.Add(new LineMatch(path, number, start, line.ToString(), spans.ToArray()));
                spans.Clear();
            }
            start = next;
        }
        return found;
    }

    /// <summary>
    /// Searches <paramref name="files"/> (sorted here by path) on up to <paramref name="parallelism"/> threads. Open
    /// documents are read from <paramref name="buffers"/> rather than disk. <paramref name="onBatch"/> receives the files
    /// with matches in path order, a few at a time, from a worker thread; it must be quick. At most <paramref name="limit"/>
    /// lines are reported, the first ones by path, after which the search stops. <paramref name="literal"/>, when given, is
    /// text every match contains (ignoring case unless <paramref name="matchCase"/>), which lets a file without it be passed over cheaply.
    /// </summary>
    public static async Task<TextSearchSummary> SearchAsync(IEnumerable<string> files, IReadOnlyDictionary<string, string> buffers, Regex pattern, int limit,
        Action<IReadOnlyList<FileMatches>> onBatch, CancellationToken token, string? literal = null, bool matchCase = false, int parallelism = 0)
    {
        var clock = Stopwatch.StartNew();
        var ordered = files.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var results = new FileMatches?[ordered.Length];
        var finished = new bool[ordered.Length];
        int skippedLarge = 0, skippedBinary = 0, unreadable = 0, searched = 0;
        // Guarded by gate: the next file to hand out, and what has been handed out so far.
        var gate = new object();
        int nextToReport = 0, lines = 0, matches = 0;
        bool limitReached = false, reportedAny = false;
        var batch = new List<FileMatches>();
        var sinceBatch = Stopwatch.StartNew();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (literal is { Length: 0 }) literal = null;

        void Report(bool final)
        {
            lock (gate)
            {
                while (!limitReached && nextToReport < ordered.Length && finished[nextToReport])
                {
                    if (results[nextToReport] is { } file)
                    {
                        if (lines + file.Lines.Count >= limit)
                        {
                            file = file with { Lines = file.Lines.Take(limit - lines).ToArray() };
                            limitReached = true;
                            stop.Cancel();
                        }
                        lines += file.Lines.Count;
                        matches += file.MatchCount;
                        batch.Add(file);
                    }
                    results[nextToReport] = null;
                    nextToReport++;
                }
                // The first matches are shown at once; after that, a few times a second.
                if (batch.Count > 0 && (final || limitReached || !reportedAny || sinceBatch.Elapsed >= BatchInterval))
                {
                    reportedAny = true;
                    onBatch(batch.ToArray());
                    batch.Clear();
                    sinceBatch.Restart();
                }
            }
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = parallelism > 0 ? parallelism : Environment.ProcessorCount, CancellationToken = stop.Token };
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, ordered.Length), options, async (index, cancellation) =>
            {
                var path = ordered[index];
                string? text = buffers.GetValueOrDefault(path);
                if (text is null)
                {
                    try
                    {
                        var (read, skipped) = await ReadAsync(path, cancellation).ConfigureAwait(false);
                        text = read;
                        if (skipped == Skipped.Large) Interlocked.Increment(ref skippedLarge);
                        else if (skipped == Skipped.Binary) Interlocked.Increment(ref skippedBinary);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        Interlocked.Increment(ref unreadable);
                    }
                }
                if (text is not null)
                {
                    Interlocked.Increment(ref searched);
                    if (literal is null || text.Contains(literal, comparison))
                    {
                        var found = FindIn(path, text, pattern, limit);
                        if (found.Count > 0) results[index] = new FileMatches(path, HashOf(text), found);
                    }
                }
                lock (gate) finished[index] = true;
                Report(final: false);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && limitReached) { }
        token.ThrowIfCancellationRequested();
        Report(final: true);
        lock (gate) return new(searched, lines, matches, limitReached, skippedLarge, skippedBinary, unreadable, clock.Elapsed);
    }

    private enum Skipped { None, Large, Binary }

    /// <summary>A file's text as the editor would decode it, or why it is not searched: too large, or binary.</summary>
    private static async Task<(string? Text, Skipped Skipped)> ReadAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > MaximumFileLength) return (null, Skipped.Large);
        var bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return IsBinary(bytes) ? (null, Skipped.Binary) : (TextEncoding.Decode(bytes).Text, Skipped.None);
    }

    /// <summary>NUL in the first 8,000 bytes, as Git judges it, unless a byte order mark says the text is UTF-16 or UTF-32.</summary>
    internal static bool IsBinary(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return false;
        return bytes[..Math.Min(bytes.Length, 8000)].Contains((byte)0);
    }
}
