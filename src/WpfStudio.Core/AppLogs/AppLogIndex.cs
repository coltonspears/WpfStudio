using System.Buffers;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WpfStudio.Core.AppLogs;

/// <summary>
/// Where an entry is in its file and what a filter needs without reading it again: 32 bytes, so a million entries take 32 MB
/// and no message string is kept.
/// </summary>
public readonly struct AppLogRow
{
    private readonly long _timeTicks;
    private readonly short _offsetMinutes;
    private readonly byte _flags;

    internal AppLogRow(long offset, int length, int line, DateTimeOffset? time, bool hasOffset, AppLogLevel level, int category)
    {
        Offset = offset;
        Length = length;
        Line = line;
        Level = level;
        Category = category;
        if (time is { } known)
        {
            _timeTicks = known.UtcTicks;
            _offsetMinutes = (short)known.Offset.TotalMinutes;
            _flags = (byte)(1 | (hasOffset ? 2 : 0));
        }
    }

    private AppLogRow(in AppLogRow row, int length)
    {
        this = row;
        Length = length;
    }

    /// <summary>Where the entry starts, in bytes.</summary>
    public long Offset { get; }
    /// <summary>The entry's bytes, its lines and their line ends included.</summary>
    public int Length { get; }
    /// <summary>The line the entry starts on, 1-based.</summary>
    public int Line { get; }
    public AppLogLevel Level { get; }
    /// <summary>The category's number in <see cref="AppLogIndex.CategoryName"/>; -1 for none.</summary>
    public int Category { get; }
    public bool HasTime => (_flags & 1) != 0;
    public bool HasOffset => (_flags & 2) != 0;
    /// <summary>The time in UTC ticks, for comparing; 0 when the entry has no time.</summary>
    public long UtcTicks => _timeTicks;
    public DateTimeOffset? Time => HasTime ? new DateTimeOffset(_timeTicks, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(_offsetMinutes)) : null;

    internal AppLogRow WithLength(int length) => new(this, length);
}

/// <summary>What one <see cref="AppLogIndex.Update"/> changed.</summary>
/// <param name="Reset">The index started again from the file's start: the first read, or the file was truncated or replaced (<paramref name="Reason"/> says which).</param>
/// <param name="FirstChanged">The first entry that is new or grew; <paramref name="Count"/> when nothing changed.</param>
public readonly record struct AppLogIndexChange(bool Reset, int FirstChanged, int Count, string? Reason)
{
    public bool Changed => Reset || FirstChanged < Count;
}

/// <summary>
/// The entries of a log file, found by reading it once as a stream of lines: each entry's offset, length, line, time, level and
/// category, and nothing more. <see cref="Update"/> reads what the file gained since the last call, and starts again when the file
/// was truncated or replaced (a rolling logger renames it and starts a new one). <see cref="Read(IEnumerable{int}, CancellationToken)"/>
/// reads entries in full when they are shown or searched. The file is opened for each call with <see cref="FileShare.ReadWrite"/>
/// and <see cref="FileShare.Delete"/>, so the app that writes it can go on writing, roll it or delete it.
/// One caller at a time: the index is not safe for calls from several threads at once.
/// </summary>
public sealed class AppLogIndex
{
    /// <summary>A file larger than this is read from this many bytes before its end, so a runaway log never fills memory.</summary>
    public const long DefaultMaxBytes = 512L * 1024 * 1024;
    /// <summary>An entry that grows past these many lines or bytes is split, so one runaway entry stays readable.</summary>
    public const int MaxEntryLines = 5000, MaxEntryBytes = 1 << 20;
    private const int ChunkBits = 12, ChunkSize = 1 << ChunkBits, BlockSize = 1 << 20, HeadBytes = 512, FingerprintBytes = 64, SampleBytes = 64 * 1024;

    private readonly long _maxBytes;
    private AppLogRow[][] _chunks = [];
    private int _count;
    private readonly Dictionary<string, int> _categoryIds = new(StringComparer.Ordinal);
    private readonly List<string> _categories = [];
    private readonly List<int> _categoryCounts = [];
    private readonly int[] _levelCounts = new int[6];
    private bool _initialized, _sampleFull;
    private long _sampleBytes;
    private long _stable;
    private int _lines, _stableLines;
    private byte[] _fingerprint = [];
    /// <summary>The last bytes read in full, and where they start: a file replaced by one that begins the same is told by these.</summary>
    private byte[] _tail = [];
    private long _tailAt;
    private int _entryLines;
    private Tentative? _tentative;
    private int _firstChanged;

    /// <summary>What reading the unfinished last line added, taken back before the next read.</summary>
    private sealed record Tentative(long End, int CountBefore, int LastLengthBefore, int EntryLinesBefore);

    public AppLogIndex(string path, long maxBytes = DefaultMaxBytes)
    {
        Path = path;
        _maxBytes = Math.Max(1024, maxBytes);
    }

    public string Path { get; }
    public AppLogFormat Format { get; private set; }
    /// <summary>Where reading starts: 0, or a line start near the end of a file larger than the limit.</summary>
    public long StartOffset { get; private set; }
    /// <summary>The file's length at the last update.</summary>
    public long Length { get; private set; }
    public int Count => _count;
    /// <summary>Counted up on every reset, so work begun on an earlier version of the file can tell it is out of date.</summary>
    public int Generation { get; private set; }

    public AppLogRow this[int index] => (uint)index < (uint)_count ? _chunks[index >> ChunkBits][index & (ChunkSize - 1)] : throw new ArgumentOutOfRangeException(nameof(index));

    public string? CategoryName(int category) => category >= 0 && category < _categories.Count ? _categories[category] : null;

    /// <summary>The categories with their entry counts, in the order they first appear.</summary>
    public IReadOnlyList<(string Name, int Count)> Categories() => [.. _categories.Select((name, index) => (name, _categoryCounts[index])).Where(pair => pair.Item2 > 0)];

    /// <summary>The number of the category with this name, or -1.</summary>
    public int CategoryId(string name) => _categoryIds.TryGetValue(name, out int id) ? id : -1;

    /// <summary>How many entries each level has, indexed by <see cref="AppLogLevel"/>.</summary>
    public IReadOnlyList<int> LevelCounts() => [.. _levelCounts];

    /// <summary>
    /// Reads what the file gained since the last call: new entries, and lines that continue the last one. Starts again from the
    /// start when the file is new to the index, shorter than what was read (truncated) or no longer begins with the same bytes
    /// (replaced). A line the writer has not finished is read too, and read again with its end on the next call.
    /// </summary>
    /// <exception cref="IOException">The file cannot be read; <see cref="FileNotFoundException"/> when it is gone.</exception>
    public AppLogIndexChange Update(CancellationToken cancellationToken = default)
    {
        using var handle = File.OpenHandle(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = RandomAccess.GetLength(handle);
        string? reason = null;
        if (_initialized)
        {
            long seen = _tentative?.End ?? _stable;
            if (length < seen) reason = "The file was truncated, so it is read again from its start.";
            else if (!SameStart(handle) || !SameTail(handle)) reason = "The file was replaced, so it is read again from its start.";
            // A format told from a few lines is told again as the file doubles, until the sample is full; a change starts again.
            else if (!_sampleFull && length - StartOffset > _sampleBytes && (_sampleBytes < 1024 || length - StartOffset >= 2 * _sampleBytes) && Detect(handle, length) != Format)
                reason = "The file's format became clear, so it is read again.";
        }
        bool reset = !_initialized || reason is not null;
        _firstChanged = int.MaxValue;
        if (reset) Begin(handle, length, cancellationToken);
        else RollBack();
        Length = length;
        Scan(handle, length, cancellationToken);
        if (_fingerprint.Length < FingerprintBytes && _stable > _fingerprint.Length) _fingerprint = ReadStart(handle, (int)Math.Min(FingerprintBytes, _stable));
        if (_tailAt + _tail.Length != _stable)
        {
            int tail = (int)Math.Min(FingerprintBytes, _stable - StartOffset);
            _tailAt = _stable - tail;
            _tail = ReadAt(handle, _tailAt, tail);
        }
        return new(reset, reset ? 0 : Math.Min(_firstChanged, _count), _count, reason);
    }

    /// <summary>The entries at these positions, read in full, in the order given. Positions in file order read fastest.</summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public IEnumerable<AppLogEntry> Read(IEnumerable<int> indices, CancellationToken cancellationToken = default)
    {
        using var handle = File.OpenHandle(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] block = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            long blockStart = -1;
            int blockLength = 0;
            foreach (int index in indices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = this[index];
                if (row.Offset < blockStart || row.Offset + row.Length > blockStart + blockLength)
                {
                    if (row.Length > block.Length)
                    {
                        ArrayPool<byte>.Shared.Return(block);
                        block = ArrayPool<byte>.Shared.Rent(row.Length);
                    }
                    blockStart = row.Offset;
                    blockLength = RandomAccess.Read(handle, block.AsSpan(0, Math.Max(row.Length, Math.Min(block.Length, BlockSize))), row.Offset);
                }
                int start = (int)(row.Offset - blockStart);
                var bytes = block.AsSpan(start, Math.Max(0, Math.Min(row.Length, blockLength - start)));
                yield return AppLogParser.Parse(Format, Text(bytes), index, row.Line, row.Offset, row.Length);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>One entry, read in full.</summary>
    public AppLogEntry Read(int index) => Read([index]).First();

    /// <summary>An entry's bytes as text: UTF-8, its lines joined by \n, without the last line end.</summary>
    private static string Text(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        string text = Encoding.UTF8.GetString(bytes);
        if (text.Contains('\r')) text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return text.TrimEnd('\n');
    }

    private void Begin(SafeFileHandle handle, long length, CancellationToken cancellationToken)
    {
        if (_initialized) Generation++;
        _initialized = true;
        _chunks = [];
        _count = 0;
        _tentative = null;
        _entryLines = 0;
        _categoryIds.Clear();
        _categories.Clear();
        _categoryCounts.Clear();
        Array.Clear(_levelCounts);
        _fingerprint = [];
        _tail = [];
        _tailAt = 0;
        StartOffset = 0;
        _lines = 0;
        if (length > _maxBytes)
        {
            // Only the end of a huge file: from the first line start in its last _maxBytes, with the lines before it counted.
            long from = length - _maxBytes;
            StartOffset = NextLineStart(handle, from, length);
            _lines = CountLines(handle, StartOffset, cancellationToken);
        }
        _stable = StartOffset;
        _stableLines = _lines;
        Format = Detect(handle, length);
    }

    /// <summary>The format, from the first lines at <see cref="StartOffset"/>; sets whether the sample was a full one.</summary>
    private AppLogFormat Detect(SafeFileHandle handle, long length)
    {
        int size = (int)Math.Min(SampleBytes, length - StartOffset);
        _sampleBytes = Math.Max(0, size);
        if (size <= 0)
        {
            _sampleFull = false;
            return AppLogFormat.Plain;
        }
        var buffer = new byte[size];
        int read = RandomAccess.Read(handle, buffer, StartOffset);
        var lines = Text(buffer.AsSpan(0, read)).Split('\n');
        // The last line may be cut by the sample's end; it still says what format it is.
        _sampleFull = lines.Length >= AppLogFormatDetector.SampleLines || read >= SampleBytes;
        return AppLogFormatDetector.Detect(lines);
    }

    /// <summary>Takes back what the unfinished last line added on the previous call.</summary>
    private void RollBack()
    {
        if (_tentative is not { } tentative) return;
        _tentative = null;
        _lines = _stableLines;
        if (_count > tentative.CountBefore)
        {
            var added = this[_count - 1];
            Tally(added, -1);
            _count--;
            _firstChanged = Math.Min(_firstChanged, _count);
        }
        else if (_count > 0 && tentative.LastLengthBefore >= 0)
        {
            Set(_count - 1, this[_count - 1].WithLength(tentative.LastLengthBefore));
            _firstChanged = Math.Min(_firstChanged, _count - 1);
        }
        _entryLines = tentative.EntryLinesBefore;
    }

    private void Scan(SafeFileHandle handle, long length, CancellationToken cancellationToken)
    {
        byte[] block = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            long position = _stable;
            while (position < length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = RandomAccess.Read(handle, block.AsSpan(0, (int)Math.Min(block.Length, length - position)), position);
                if (read <= 0) break;
                var span = block.AsSpan(0, read);
                int consumed = 0;
                while (consumed < read)
                {
                    int end = span[consumed..].IndexOf((byte)'\n');
                    if (end < 0) break;
                    Line(span.Slice(consumed, end), position + consumed, position + consumed + end + 1);
                    consumed += end + 1;
                }
                if (consumed == 0)
                {
                    // The unfinished last line is read below; a line longer than a block is cut into blocks.
                    if (position + read >= length) break;
                    Line(span, position, position + read);
                    consumed = read;
                }
                position += consumed;
                _stable = position;
                _stableLines = _lines;
            }
            if (position < length)
            {
                var last = _count > 0 ? this[_count - 1] : default;
                _tentative = new(length, _count, _count > 0 ? last.Length : -1, _entryLines);
                int size = (int)Math.Min(block.Length, length - position);
                int read = RandomAccess.Read(handle, block.AsSpan(0, size), position);
                Line(block.AsSpan(0, read), position, position + read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>One line, without its \n: it starts an entry or continues the last one.</summary>
    private void Line(ReadOnlySpan<byte> bytes, long start, long end)
    {
        _lines++;
        if (start == 0 && bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        if (bytes.Length > 0 && bytes[^1] == (byte)'\r') bytes = bytes[..^1];
        bool blank = bytes.Trim(" \t"u8).IsEmpty;
        AppLogHead head = default;
        bool starts;
        if (AppLogFormatDetector.IsJson(Format) && !blank && bytes.TrimStart(" \t"u8) is [(byte)'{', ..] && AppLogJson.TryHead(Format, bytes, out head)) starts = true;
        else
        {
            Span<char> chars = stackalloc char[HeadBytes];
            int count = Encoding.UTF8.GetChars(bytes[..Math.Min(bytes.Length, HeadBytes)], chars);
            var text = chars[..count];
            if (AppLogFormatDetector.IsJson(Format))
            {
                starts = !blank;
                if (starts) head = AppLogTextRules.Plain(text);
            }
            else if (Format == AppLogFormat.Plain)
            {
                starts = !blank;
                if (starts) head = AppLogTextRules.Plain(text);
            }
            else starts = AppLogTextRules.TryHead(Format, text, out head);
            // Text before the file's first entry is an entry of its own.
            if (!starts && _count == 0)
            {
                starts = true;
                head = AppLogTextRules.Plain(text);
            }
        }
        if (!starts && _count > 0)
        {
            var last = this[_count - 1];
            if (_entryLines < MaxEntryLines && end - last.Offset <= MaxEntryBytes)
            {
                Set(_count - 1, last.WithLength((int)(end - last.Offset)));
                _entryLines++;
                _firstChanged = Math.Min(_firstChanged, _count - 1);
                return;
            }
            // A runaway entry: the line starts a new one with the same time, level and category.
            Append(new AppLogRow(start, (int)(end - start), _lines, last.Time, last.HasOffset, last.Level, last.Category));
            return;
        }
        int category = head.Category is { } name ? Intern(name) : -1;
        Append(new AppLogRow(start, (int)(end - start), _lines, head.Time, head.HasOffset, head.Level ?? AppLogLevel.Information, category));
    }

    private void Append(AppLogRow row)
    {
        int chunk = _count >> ChunkBits;
        if (chunk >= _chunks.Length)
        {
            var grown = new AppLogRow[Math.Max(4, _chunks.Length * 2)][];
            Array.Copy(_chunks, grown, _chunks.Length);
            _chunks = grown;
        }
        _chunks[chunk] ??= new AppLogRow[ChunkSize];
        _chunks[chunk][_count & (ChunkSize - 1)] = row;
        _firstChanged = Math.Min(_firstChanged, _count);
        _count++;
        _entryLines = 1;
        Tally(row, 1);
    }

    private void Set(int index, AppLogRow row) => _chunks[index >> ChunkBits][index & (ChunkSize - 1)] = row;

    private void Tally(AppLogRow row, int by)
    {
        _levelCounts[(int)row.Level] += by;
        if (row.Category >= 0) _categoryCounts[row.Category] += by;
    }

    private int Intern(string name)
    {
        if (_categoryIds.TryGetValue(name, out int id)) return id;
        id = _categories.Count;
        _categoryIds[name] = id;
        _categories.Add(name);
        _categoryCounts.Add(0);
        return id;
    }

    private bool SameStart(SafeFileHandle handle)
    {
        if (_fingerprint.Length == 0) return true;
        var now = ReadStart(handle, _fingerprint.Length);
        return now.AsSpan().SequenceEqual(_fingerprint);
    }

    /// <summary>Whether the bytes last read in full are still there: a log only grows, so a change before its end means another file.</summary>
    private bool SameTail(SafeFileHandle handle)
    {
        if (_tail.Length == 0) return true;
        return ReadAt(handle, _tailAt, _tail.Length).AsSpan().SequenceEqual(_tail);
    }

    private static byte[] ReadStart(SafeFileHandle handle, int count) => ReadAt(handle, 0, count);

    private static byte[] ReadAt(SafeFileHandle handle, long offset, int count)
    {
        var bytes = new byte[count];
        int read = count == 0 ? 0 : RandomAccess.Read(handle, bytes, offset);
        return read == count ? bytes : bytes[..read];
    }

    private static long NextLineStart(SafeFileHandle handle, long from, long length)
    {
        var buffer = new byte[64 * 1024];
        for (long position = from; position < length;)
        {
            int read = RandomAccess.Read(handle, buffer, position);
            if (read <= 0) break;
            int newline = buffer.AsSpan(0, read).IndexOf((byte)'\n');
            if (newline >= 0) return position + newline + 1;
            position += read;
        }
        return from;
    }

    private static int CountLines(SafeFileHandle handle, long end, CancellationToken cancellationToken)
    {
        byte[] block = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            int lines = 0;
            for (long position = 0; position < end;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = RandomAccess.Read(handle, block.AsSpan(0, (int)Math.Min(block.Length, end - position)), position);
                if (read <= 0) break;
                lines += block.AsSpan(0, read).Count((byte)'\n');
                position += read;
            }
            return lines;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }
}
