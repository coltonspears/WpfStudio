namespace WpfStudio.Runtime.Debugging;

/// <summary>Calls without source that follow each other on a stack, such as those of WPF between two methods of the program, as one row.</summary>
public sealed record ExternalFrames(IReadOnlyList<DebugFrame> Frames)
{
    public string Name => $"External code · {Frames.Count} calls";

    /// <summary>The calls, the latest first, for the row's tooltip.</summary>
    public string Calls
    {
        get
        {
            const int Shown = 12;
            var names = string.Join(Environment.NewLine, Frames.Take(Shown).Select(frame => frame.Name));
            return Frames.Count > Shown ? $"{names}{Environment.NewLine}and {Frames.Count - Shown} more" : names;
        }
    }

    /// <summary>
    /// The rows of a stack: its frames, and one row for each run of them without source. The latest call stays as it is, because the
    /// program is stopped there. So does a stack that has no source at all.
    /// </summary>
    public static IReadOnlyList<object> Group(IReadOnlyList<DebugFrame> frames)
    {
        if (frames.All(IsExternal)) return frames;
        var rows = new List<object>();
        for (var index = 0; index < frames.Count;)
        {
            var end = index;
            while (end < frames.Count && end > 0 && IsExternal(frames[end])) end++;
            if (end - index > 1)
            {
                rows.Add(new ExternalFrames([.. frames.Skip(index).Take(end - index)]));
                index = end;
            }
            else rows.Add(frames[index++]);
        }
        return rows;
    }

    private static bool IsExternal(DebugFrame frame) => frame.Location.Length == 0;
}
