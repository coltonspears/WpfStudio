using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Git;

public enum PatchLineKind { Context, Removed, Added }

/// <summary>
/// One line of a hunk. <see cref="Text"/> is the line without its <c>\n</c> (a CRLF file keeps its <c>\r</c>).
/// <see cref="NoNewline"/> marks the last line of a side that has no line break after it.
/// </summary>
public sealed record PatchLine(PatchLineKind Kind, string Text, int? OldLine, int? NewLine, bool NoNewline = false)
{
    public bool IsChange => Kind != PatchLineKind.Context;
}

public sealed record PatchHunk(int OldStart, int OldCount, int NewStart, int NewCount, string Section, IReadOnlyList<PatchLine> Lines);

/// <summary>One file of a <c>git diff</c> patch: its header lines (up to the first hunk) and its hunks.</summary>
public sealed record FilePatch(IReadOnlyList<string> Header, IReadOnlyList<PatchHunk> Hunks)
{
    public bool IsNew => Header.Any(line => line.StartsWith("new file mode ", StringComparison.Ordinal));
    public bool IsDeleted => Header.Any(line => line.StartsWith("deleted file mode ", StringComparison.Ordinal));
    public bool IsBinary => Header.Any(line => line.StartsWith("Binary files ", StringComparison.Ordinal) || line == "GIT binary patch");
    public bool IsRename => Header.Any(line => line.StartsWith("rename from ", StringComparison.Ordinal) || line.StartsWith("copy from ", StringComparison.Ordinal));
    public IEnumerable<PatchLine> Changes => Hunks.SelectMany(hunk => hunk.Lines).Where(line => line.IsChange);
}

/// <summary>
/// Lines picked in a diff: removed lines by their number on the old side, added lines by their number on the new side.
/// The texts, when given, are what the reader saw; a line whose text differs in Git's diff refuses the selection, because the
/// file changed after the diff was shown.
/// </summary>
public sealed record PatchSelection(IReadOnlyDictionary<int, string?> OldLines, IReadOnlyDictionary<int, string?> NewLines)
{
    public static PatchSelection Of(IEnumerable<int> oldLines, IEnumerable<int> newLines) =>
        new(oldLines.Distinct().ToDictionary(line => line, _ => (string?)null), newLines.Distinct().ToDictionary(line => line, _ => (string?)null));

    public bool IsEmpty => OldLines.Count == 0 && NewLines.Count == 0;
    public int Count => OldLines.Count + NewLines.Count;

    public bool Contains(PatchLine line) => line.Kind switch
    {
        PatchLineKind.Removed => line.OldLine is { } old && OldLines.ContainsKey(old),
        PatchLineKind.Added => line.NewLine is { } added && NewLines.ContainsKey(added),
        _ => false
    };
}

/// <summary>
/// Reads a <c>git diff</c> patch and builds the patch of only some of its lines, for staging, unstaging or discarding part of a
/// file. The text is expected one character per byte (Latin-1), so the bytes of any encoding survive the round trip to
/// <c>git apply</c> unchanged.
/// </summary>
public static class GitPatch
{
    public const string NoNewlineMarker = "\\ No newline at end of file";

    public static IReadOnlyList<FilePatch> Parse(string patch)
    {
        var lines = patch.Split('\n');
        // The text ends with a line break, which leaves one empty entry that is not a line.
        var count = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        var files = new List<FilePatch>();
        var index = 0;
        while (index < count)
        {
            if (!lines[index].StartsWith("diff --git ", StringComparison.Ordinal))
            {
                index++;
                continue;
            }
            var header = new List<string> { lines[index++] };
            while (index < count && !lines[index].StartsWith("@@ ", StringComparison.Ordinal) && !lines[index].StartsWith("diff --git ", StringComparison.Ordinal))
                header.Add(lines[index++]);
            var hunks = new List<PatchHunk>();
            while (index < count && lines[index].StartsWith("@@ ", StringComparison.Ordinal))
                hunks.Add(ParseHunk(lines, count, ref index));
            files.Add(new(header, hunks));
        }
        return files;
    }

    private static PatchHunk ParseHunk(string[] lines, int count, ref int index)
    {
        var heading = lines[index++];
        var end = heading.IndexOf(" @@", 3, StringComparison.Ordinal);
        if (end < 0) throw new InvalidOperationException("Git returned a hunk header that could not be read.");
        var ranges = heading[3..end].Split(' ');
        if (ranges.Length != 2 || ranges[0][0] != '-' || ranges[1][0] != '+') throw new InvalidOperationException("Git returned a hunk header that could not be read.");
        var (oldStart, oldCount) = Range(ranges[0][1..]);
        var (newStart, newCount) = Range(ranges[1][1..]);
        var section = heading[(end + 3)..];
        var body = new List<PatchLine>();
        int oldLeft = oldCount, newLeft = newCount;
        int oldLine = oldCount == 0 ? oldStart + 1 : oldStart, newLine = newCount == 0 ? newStart + 1 : newStart;
        while (index < count && (oldLeft > 0 || newLeft > 0 || lines[index].StartsWith('\\')))
        {
            var line = lines[index++];
            if (line.StartsWith('\\'))
            {
                if (body.Count > 0) body[^1] = body[^1] with { NoNewline = true };
                continue;
            }
            // Some tools strip the space of an empty context line.
            var marker = line.Length == 0 ? ' ' : line[0];
            var text = line.Length == 0 ? "" : line[1..];
            switch (marker)
            {
                case ' ':
                    body.Add(new(PatchLineKind.Context, text, oldLine++, newLine++));
                    oldLeft--;
                    newLeft--;
                    break;
                case '-':
                    body.Add(new(PatchLineKind.Removed, text, oldLine++, null));
                    oldLeft--;
                    break;
                case '+':
                    body.Add(new(PatchLineKind.Added, text, null, newLine++));
                    newLeft--;
                    break;
                default:
                    throw new InvalidOperationException("Git returned a hunk line that could not be read.");
            }
            if (oldLeft < 0 || newLeft < 0) throw new InvalidOperationException("Git returned a hunk longer than its header says.");
        }
        if (oldLeft != 0 || newLeft != 0) throw new InvalidOperationException("Git returned a hunk shorter than its header says.");
        return new(oldStart, oldCount, newStart, newCount, section, body);

        static (int Start, int Count) Range(string text)
        {
            var parts = text.Split(',');
            var start = int.Parse(parts[0], CultureInfo.InvariantCulture);
            return (start, parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 1);
        }
    }

    /// <summary>
    /// Checks <paramref name="selection"/> against the patch: every picked line must be a change in it, with the text the reader saw.
    /// Returns the problem, or null when the selection fits.
    /// </summary>
    public static string? Verify(FilePatch file, PatchSelection selection)
    {
        if (selection.IsEmpty) return "Select the changed lines first.";
        if (file.IsBinary) return "This is a binary file. Stage or discard the whole file instead.";
        if (file.IsRename) return "This change renames the file. Stage or unstage the whole file instead.";
        var removed = file.Changes.Where(line => line.Kind == PatchLineKind.Removed).ToDictionary(line => line.OldLine!.Value);
        var added = file.Changes.Where(line => line.Kind == PatchLineKind.Added).ToDictionary(line => line.NewLine!.Value);
        foreach (var (number, text) in selection.OldLines)
            if (!removed.TryGetValue(number, out var line) || !SameText(line.Text, text)) return Stale(number);
        foreach (var (number, text) in selection.NewLines)
            if (!added.TryGetValue(number, out var line) || !SameText(line.Text, text)) return Stale(number);
        return null;

        static string Stale(int number) => $"Line {number} is not a change in Git's current diff. The file may have changed since the diff was shown: look at the diff again and select the lines anew.";
    }

    /// <summary>
    /// The patch that applies only the selected changes. Forward (<paramref name="reverse"/> false) the result is applied as it is,
    /// to the old side (staging lines into the index): lines not picked keep the old side as it is. Reverse the result is applied
    /// with <c>git apply -R</c> to the new side (unstaging, or discarding from the working tree): lines not picked keep the new side.
    /// Hunk headers are recomputed; a new or deleted file that only partly changes becomes a modification. Null when nothing is picked.
    /// </summary>
    public static string? Build(FilePatch file, PatchSelection selection, bool reverse)
    {
        var output = new StringBuilder();
        var delta = 0;
        var keptOld = 0;
        var keptNew = 0;
        var hunks = new List<(int OldStart, int OldCount, int NewStart, int NewCount, string Section, List<(char Marker, string Text, bool NoNewline)> Lines)>();
        foreach (var hunk in file.Hunks)
        {
            var lines = new List<(char Marker, string Text, bool NoNewline)>();
            var changed = false;
            for (var index = 0; index < hunk.Lines.Count;)
            {
                if (!hunk.Lines[index].IsChange)
                {
                    lines.Add((' ', hunk.Lines[index].Text, hunk.Lines[index].NoNewline));
                    index++;
                    continue;
                }
                var end = index;
                while (end < hunk.Lines.Count && hunk.Lines[end].IsChange) end++;
                changed |= EmitGroup(hunk.Lines.Skip(index).Take(end - index).ToList(), selection, reverse, lines);
                index = end;
            }
            if (!changed) continue;
            var oldCount = lines.Count(line => line.Marker != '+');
            var newCount = lines.Count(line => line.Marker != '-');
            int oldStart, newStart;
            if (!reverse)
            {
                oldStart = hunk.OldStart;
                var firstOld = oldCount > 0 ? oldStart : oldStart + 1;
                newStart = newCount > 0 ? firstOld + delta : firstOld + delta - 1;
            }
            else
            {
                newStart = hunk.NewStart;
                var firstNew = newCount > 0 ? newStart : newStart + 1;
                oldStart = oldCount > 0 ? firstNew - delta : firstNew - delta - 1;
            }
            delta += newCount - oldCount;
            keptOld += oldCount;
            keptNew += newCount;
            hunks.Add((oldStart, oldCount, newStart, newCount, hunk.Section, lines));
        }
        if (hunks.Count == 0) return null;
        // A side that keeps lines is not empty, so the file is no longer created or deleted by the patch.
        var isNew = file.IsNew && keptOld == 0;
        var isDeleted = file.IsDeleted && keptNew == 0;
        var oldPath = file.Header.FirstOrDefault(line => line.StartsWith("--- ", StringComparison.Ordinal))?[4..];
        var newPath = file.Header.FirstOrDefault(line => line.StartsWith("+++ ", StringComparison.Ordinal))?[4..];
        if (oldPath is null || newPath is null) throw new InvalidOperationException("Git's patch has no file names.");
        if (oldPath == "/dev/null" && !isNew) oldPath = SwapPrefix(newPath, "b/", "a/");
        if (newPath == "/dev/null" && !isDeleted) newPath = SwapPrefix(oldPath, "a/", "b/");
        output.Append(file.Header[0]).Append('\n');
        foreach (var line in file.Header)
            if ((isNew && line.StartsWith("new file mode ", StringComparison.Ordinal)) || (isDeleted && line.StartsWith("deleted file mode ", StringComparison.Ordinal)))
                output.Append(line).Append('\n');
        output.Append("--- ").Append(oldPath).Append('\n').Append("+++ ").Append(newPath).Append('\n');
        foreach (var hunk in hunks)
        {
            output.Append(CultureInfo.InvariantCulture, $"@@ -{hunk.OldStart},{hunk.OldCount} +{hunk.NewStart},{hunk.NewCount} @@{hunk.Section}\n");
            foreach (var (marker, text, noNewline) in hunk.Lines)
            {
                output.Append(marker).Append(text).Append('\n');
                if (noNewline) output.Append(NoNewlineMarker).Append('\n');
            }
        }
        return output.ToString();
    }

    /// <summary>
    /// Emits one run of changed lines. The removed and added lines are paired by position, so a picked replacement takes the
    /// place of the line it replaces and an unpicked one keeps its place. A line without a final line break can only end a side,
    /// so it goes last. True when a picked change was emitted.
    /// </summary>
    private static bool EmitGroup(List<PatchLine> group, PatchSelection selection, bool reverse, List<(char Marker, string Text, bool NoNewline)> lines)
    {
        var removed = group.Where(line => line.Kind == PatchLineKind.Removed).ToList();
        var added = group.Where(line => line.Kind == PatchLineKind.Added).ToList();
        var changed = false;
        var ordered = new List<PatchLine>();
        for (var index = 0; index < Math.Max(removed.Count, added.Count); index++)
        {
            if (index < removed.Count && !removed[index].NoNewline) ordered.Add(removed[index]);
            if (index < added.Count && !added[index].NoNewline) ordered.Add(added[index]);
        }
        ordered.AddRange(removed.Where(line => line.NoNewline));
        ordered.AddRange(added.Where(line => line.NoNewline));
        for (var index = 0; index < ordered.Count; index++)
        {
            var line = ordered[index];
            var picked = selection.Contains(line);
            var following = ordered.Skip(index + 1);
            if (line.Kind == PatchLineKind.Removed)
            {
                if (picked)
                {
                    // Reverse rebuilds the old side: a kept line after this one means it is no longer the last, so it gains a break.
                    var later = reverse && following.Any(next => next.Kind == PatchLineKind.Added && !selection.Contains(next));
                    lines.Add(('-', line.Text, line.NoNewline && !later));
                    changed = true;
                }
                else if (!reverse)
                {
                    // Not picked, so it stays. As the old side's last line without a break it cannot be followed by kept additions:
                    // it is removed and added back with a line break, the one change those additions require.
                    if (line.NoNewline && following.Any(next => next.Kind == PatchLineKind.Added && selection.Contains(next)))
                    {
                        lines.Add(('-', line.Text, true));
                        lines.Add(('+', line.Text, false));
                    }
                    else lines.Add((' ', line.Text, line.NoNewline));
                }
            }
            else if (picked)
            {
                lines.Add(('+', line.Text, line.NoNewline));
                changed = true;
            }
            else if (reverse) lines.Add((' ', line.Text, line.NoNewline));
        }
        return changed;
    }

    /// <summary>Turns <c>a/path</c> into <c>b/path</c> (or back), also inside Git's quotes.</summary>
    private static string SwapPrefix(string path, string from, string to) =>
        path.StartsWith(from, StringComparison.Ordinal) ? to + path[from.Length..]
        : path.StartsWith("\"" + from, StringComparison.Ordinal) ? "\"" + to + path[(from.Length + 1)..]
        : path;

    /// <summary>
    /// Compares a patch line (bytes as Latin-1) with what the reader saw (decoded text, line break removed). A line that is not
    /// valid UTF-8 cannot be compared here and is accepted; the line number still has to match a change.
    /// </summary>
    private static bool SameText(string patchText, string? shown)
    {
        if (shown is null) return true;
        var bytes = Encoding.Latin1.GetBytes(patchText.TrimEnd('\r'));
        string decoded;
        try
        {
            decoded = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return true;
        }
        return string.Equals(decoded.TrimStart('\uFEFF'), shown.TrimEnd('\r').TrimStart('\uFEFF'), StringComparison.Ordinal);
    }
}
