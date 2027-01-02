namespace WpfStudio.Extensions.Templates;

/// <summary>
/// A template that an extension brings.
/// </summary>
public sealed record ExtensionTemplate
{
    /// <summary>
    /// The <c>.vstemplate</c> file.
    /// </summary>
    public required string File { get; init; }

    /// <summary>
    /// What it makes.
    /// </summary>
    public required TemplateKind Kind { get; init; }

    /// <summary>
    /// Its name for people.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The name of the extension that brings it.
    /// </summary>
    public string Source { get; init; } = "";

    /// <summary>
    /// What it is for.
    /// </summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// The kind of project that it is for, such as <c>CSharp</c>, or empty.
    /// </summary>
    public string Language { get; init; } = "";

    /// <summary>
    /// The name that is suggested, or empty.
    /// </summary>
    public string DefaultName { get; init; } = "";

    /// <summary>
    /// Where it stands among the others. Lower numbers come first.
    /// </summary>
    public int Order { get; init; } = 100;

    /// <summary>
    /// Whether it is only used by other templates.
    /// </summary>
    public bool IsHidden { get; init; }

    /// <summary>
    /// The project file, or null for items and groups.
    /// </summary>
    public TemplateFile? ProjectFile { get; init; }

    /// <summary>
    /// The other files.
    /// </summary>
    public IReadOnlyList<TemplateFile> Files { get; init; } = [];

    /// <summary>
    /// The projects of a group.
    /// </summary>
    public IReadOnlyList<TemplateProject> Projects { get; init; } = [];

    /// <summary>
    /// The parameters that the template itself adds.
    /// </summary>
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The classes that take part.
    /// </summary>
    public IReadOnlyList<TemplateWizard> Wizards { get; init; } = [];

    /// <summary>
    /// What the template tells those classes, as XML.
    /// </summary>
    public string WizardData { get; init; } = "";

    /// <summary>
    /// The folder with the template's files.
    /// </summary>
    public string Folder => Path.GetDirectoryName(File) ?? "";
}
