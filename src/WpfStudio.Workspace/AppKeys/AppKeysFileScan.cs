namespace WpfStudio.Workspace.AppKeys;

/// <summary>A <c>CommandBinding</c>: which command it takes up and where, which makes the command's gestures work there.</summary>
internal sealed record AppKeysCommandUse(string CommandId, string Command, string Path, int Line, int Column, int Start, int Length)
{
    /// <summary>The class whose code adds it, for one made in C#.</summary>
    public string? CodeClass { get; init; }
}

/// <summary>A gesture that a command defined in code carries, where it is written.</summary>
internal sealed record AppKeysCommandGesture(string CommandId, AppKeysGesture? Gesture, string GestureText, string Path, int Line, int Column, int Start, int Length)
{
    /// <summary>The class whose code makes it.</summary>
    public string? CodeClass { get; init; }
}

/// <summary>What one XAML or C# file says about keys, before the files of a project are put together.</summary>
internal sealed class AppKeysFileScan(string path)
{
    public string Path { get; } = path;
    /// <summary>The XAML root's x:Class, in full.</summary>
    public string? ClassName { get; set; }
    /// <summary>The root as people name it: the class's own name, or the root element's.</summary>
    public string RootName { get; set; } = "";
    /// <summary>The root element: Window, UserControl, Page.</summary>
    public string RootKind { get; set; } = "";
    public List<AppKeysBinding> Bindings { get; } = [];
    public List<AppKeysFinding> Findings { get; } = [];
    public List<AppKeysCommandUse> CommandBindings { get; } = [];
    public List<AppKeysCommandGesture> CommandGestures { get; } = [];
    /// <summary>The controls with keys of their own anywhere in the file.</summary>
    public List<AppKeysControl> Controls { get; } = [];
    /// <summary>The custom elements the markup shows, by their class's own name: the views a window contains.</summary>
    public HashSet<string> Uses { get; } = new(StringComparer.Ordinal);
    /// <summary>Whether the markup handles KeyDown or PreviewKeyDown on something other than a control with keys of its own.</summary>
    public bool HandlesKeys { get; set; }
    /// <summary>For C#: the classes that handle KeyDown or PreviewKeyDown in code.</summary>
    public HashSet<string> ClassesHandlingKeys { get; } = new(StringComparer.Ordinal);
}

/// <summary>Turns offsets into 1-based lines and columns.</summary>
internal sealed class AppKeysLines
{
    private readonly int[] _starts;

    public AppKeysLines(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
            if (text[i] == '\n') starts.Add(i + 1);
        _starts = [.. starts];
    }

    public (int Line, int Column) At(int offset)
    {
        var index = Array.BinarySearch(_starts, offset);
        if (index < 0) index = ~index - 1;
        index = Math.Max(0, index);
        return (index + 1, offset - _starts[index] + 1);
    }
}
