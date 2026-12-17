namespace WpfStudio.Core.EditorConfig;

/// <summary>
/// How one file is indented: <paramref name="Size"/> columns per level, with spaces or tabs. <paramref name="Source"/> is
/// the <c>.editorconfig</c> that decided it, or null when the editor settings did.
/// </summary>
public sealed record EditorIndentation(int Size, bool UseSpaces, string? Source)
{
    public const int MinimumSize = 1, MaximumSize = 16;

    /// <summary>"Spaces: 4" or "Tabs: 4", as the status bar shows it.</summary>
    public string Label => (UseSpaces ? "Spaces: " : "Tabs: ") + Size;

    /// <summary>One level of indentation as text.</summary>
    public string Unit => UseSpaces ? new string(' ', Size) : "\t";

    /// <summary>
    /// The indentation <paramref name="properties"/> asks for, falling back to the editor settings for what it does not
    /// say. With tabs, the size is the tab width, since that is how wide a level then looks.
    /// </summary>
    public static EditorIndentation Resolve(EditorConfigProperties? properties, int defaultSize, bool defaultSpaces)
    {
        var useSpaces = properties?.UseTabs is { } tabs ? !tabs : defaultSpaces;
        var size = (useSpaces ? properties?.IndentSize : properties?.TabWidth ?? properties?.IndentSize) ?? defaultSize;
        return new(Math.Clamp(size, MinimumSize, MaximumSize), useSpaces, properties?.IndentationSource);
    }
}
