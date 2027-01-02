namespace WpfStudio.Extensions.Templates;

/// <summary>
/// A file that a template makes.
/// </summary>
/// <param name="Source">The file to copy, from the template's folder.</param>
/// <param name="Target">Where the copy goes, which may hold parameters, or empty for the name of the source.</param>
public sealed record TemplateFile(string Source, string Target)
{
    /// <summary>
    /// Whether parameters in the text are replaced.
    /// </summary>
    public bool IsFilled { get; init; }

    /// <summary>
    /// Whether the file is shown once it is made.
    /// </summary>
    public bool IsOpened { get; init; }

    /// <summary>
    /// The custom tool that the file gets, or empty.
    /// </summary>
    public string CustomTool { get; init; } = "";
}
