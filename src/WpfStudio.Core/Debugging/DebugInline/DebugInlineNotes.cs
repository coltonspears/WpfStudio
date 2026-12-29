using System.Text;

namespace WpfStudio.Core.Debugging.DebugInline;

/// <summary>A variable of the stopped frame, or a member of its <c>this</c>, as the debugger shows it.</summary>
public sealed record DebugInlineVariable(string Name, string Value, string? Type = null);

/// <summary>
/// One value at the end of a line: <paramref name="Label"/> is the name as the line reads it (<c>this.name</c> when a local of
/// the same name hides the member), <paramref name="Value"/> is shortened to one line, and <paramref name="Changed"/> is true when
/// the value differs from the one shown at the previous stop in the same frame. <paramref name="Pinned"/> is true for an
/// expression the user keeps on the line.
/// </summary>
public sealed record DebugInlineValue(string Label, string Value, bool Changed, bool Pinned = false)
{
    public override string ToString() => Label + " = " + Value;
}

/// <summary>The values shown after one line: at most <see cref="DebugInlineValues.MaxValuesPerLine"/>, then "…" when <paramref name="More"/>.</summary>
public sealed record DebugInlineNote(int Line, IReadOnlyList<DebugInlineValue> Values, bool More)
{
    public const string Separator = ", ";
    public const string Ellipsis = "…";

    /// <summary>The note as it is drawn, such as <c>count = 3, name = "Ada", …</c>.</summary>
    public string Text
    {
        get
        {
            var text = new StringBuilder();
            foreach (var value in Values)
            {
                if (text.Length > 0) text.Append(Separator);
                text.Append(value.Label).Append(" = ").Append(value.Value);
            }
            if (More) text.Append(Separator).Append(Ellipsis[0]);
            return text.ToString();
        }
    }
}

/// <summary>
/// Every line's note for one stop in one file, computed once and then only read: drawing a line looks its note up by number.
/// <see cref="FirstLine"/> to <see cref="LastLine"/> is the stretch that was read (the enclosing member up to the stopped line),
/// and <see cref="Steps"/> how many characters reading it took.
/// </summary>
public sealed class DebugInlineNotes(int firstLine, int lastLine, IReadOnlyDictionary<int, DebugInlineNote> lines, int steps)
{
    public static DebugInlineNotes Empty { get; } = new(0, 0, new Dictionary<int, DebugInlineNote>(), 0);

    public int FirstLine { get; } = firstLine;
    public int LastLine { get; } = lastLine;
    public IReadOnlyDictionary<int, DebugInlineNote> Lines { get; } = lines;
    public int Steps { get; } = steps;
    public int Count => Lines.Count;

    /// <summary>The note after a 1-based line; null when the line has none.</summary>
    public DebugInlineNote? At(int line) => Lines.TryGetValue(line, out var note) ? note : null;

    /// <summary>
    /// These notes with the pinned values of some lines, which come first on their line and take the place of the same
    /// name's own value there.
    /// </summary>
    public DebugInlineNotes WithPinned(IEnumerable<(int Line, DebugInlineValue Value)> pinned)
    {
        var lines = new Dictionary<int, DebugInlineNote>(Lines);
        foreach (var line in pinned.GroupBy(pin => pin.Line, pin => pin.Value))
        {
            var labels = line.Select(value => value.Label).ToHashSet(StringComparer.Ordinal);
            var own = At(line.Key);
            var others = own?.Values.Where(value => !labels.Contains(value.Label)) ?? [];
            lines[line.Key] = new DebugInlineNote(line.Key, [.. line, .. others], own?.More ?? false);
        }
        return new DebugInlineNotes(FirstLine, LastLine, lines, Steps);
    }
}
