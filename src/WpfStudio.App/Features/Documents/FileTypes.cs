using System.IO;
using WpfStudio.Extensions.Grammars.Typing;

namespace WpfStudio.App.Features.Documents;

/// <summary>What a file opens as.</summary>
public enum FileOpening { Text, Image, Binary }

/// <summary>The rendered view an editor can show beside or instead of its source.</summary>
public enum PreviewKind { None, Markdown, Table }

/// <summary>What the IDE knows about one kind of file.</summary>
/// <param name="Label">The document's kind, as the bar above the editor names it.</param>
/// <param name="Language">The language it is written in, as the status bar names it.</param>
/// <param name="Icon">A <see cref="Controls.StudioIcon"/> kind.</param>
/// <param name="Highlighting">The AvalonEdit definition that colours it, or null for uncoloured text.</param>
/// <param name="Comment">What Ctrl+/ puts before a line, or <see cref="MarkupComment"/> to wrap the lines in one comment.</param>
public sealed record FileType(string Label, string Language, string Icon = "File", string? Highlighting = null, string? Comment = null, PreviewKind Preview = PreviewKind.None, FileOpening Opening = FileOpening.Text)
{
    public const string MarkupComment = "<!--";
    /// <summary>Folded by element, whatever the extension.</summary>
    public bool IsXml => Highlighting == "XML";

    /// <summary>
    /// How an extension says that it is typed. Null when none does.
    /// </summary>
    public LanguageRules? Rules { get; init; }
}

/// <summary>
/// Every file extension the IDE treats specially, in one table: how the file opens, what it is called, and how it is
/// coloured, folded, commented and previewed. Anything not listed opens as plain text.
/// </summary>
public static class FileTypes
{
    public static FileType PlainText { get; } = new("Plain text", "Plain text");

    private static readonly FileType Xml = new("XML", "XML", Highlighting: "XML", Comment: FileType.MarkupComment);
    private static readonly FileType Project = Xml with { Label = "Project file", Icon = "Project" };
    private static readonly FileType FSharp = new("F#", "F#", Highlighting: OwnHighlighting.FSharp, Comment: "//");
    private static readonly FileType Json = new("JSON", "JSON", Highlighting: "JavaScript");
    private static readonly FileType Script = new("JavaScript", "JavaScript", Highlighting: "JavaScript", Comment: "//");
    private static readonly FileType Html = new("HTML", "HTML", Highlighting: "HTML", Comment: FileType.MarkupComment);
    private static readonly FileType PowerShell = new("PowerShell", "PowerShell", Highlighting: "PowerShell", Comment: "#");
    private static readonly FileType Yaml = new("YAML", "YAML", Comment: "#");
    private static readonly FileType Markdown = new("Markdown", "Markdown", Highlighting: "MarkDown", Comment: FileType.MarkupComment, Preview: PreviewKind.Markdown);
    private static readonly FileType Image = new("Image", "Image", "Asset", Opening: FileOpening.Image);
    private static readonly FileType Font = new("Font", "Font", "Asset", Opening: FileOpening.Binary);
    private static readonly FileType Binary = new("Binary", "Binary", Opening: FileOpening.Binary);

    private static readonly Dictionary<string, FileType> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = new("C#", "C#", "CSharp", "C#", "//"),
        [".csx"] = new("C# script", "C#", "CSharp", "C#", "//"),
        [".fs"] = FSharp,
        [".fsi"] = FSharp with { Label = "F# signature" },
        [".fsx"] = FSharp with { Label = "F# script" },
        [".xaml"] = new("XAML", "XAML", "Xaml", "XML", FileType.MarkupComment),
        [".sql"] = new("SQL", "SQL", "Sql", "TSQL", "--"),
        // Written by Show IL. The editor library does not know it either.
        [".il"] = new("IL", "IL", Highlighting: OwnHighlighting.IntermediateLanguage, Comment: "//"),

        // Solutions and projects. A .sln is neither XML nor a language the editor library knows; OwnHighlighting describes it.
        [".sln"] = new("Solution file", "Solution", "Project", OwnHighlighting.Solution, "#"),
        [".slnx"] = Xml with { Label = "Solution file", Icon = "Project" },
        [".slnf"] = Json with { Label = "Solution filter", Icon = "Project" },
        [".csproj"] = Project, [".vbproj"] = Project, [".fsproj"] = Project, [".vcxproj"] = Project, [".sqlproj"] = Project, [".wapproj"] = Project, [".shproj"] = Project, [".proj"] = Project,
        [".pubxml"] = Xml with { Label = "Publish profile" },
        [".user"] = Xml with { Label = "User settings" },
        [".props"] = Xml, [".targets"] = Xml, [".projitems"] = Xml, [".resx"] = Xml, [".nuspec"] = Xml, [".ruleset"] = Xml, [".runsettings"] = Xml, [".vsixmanifest"] = Xml,
        [".config"] = Xml with { Label = "Configuration" },
        [".manifest"] = Xml with { Label = "Manifest" },

        [".xml"] = Xml, [".xsd"] = Xml, [".xsl"] = Xml, [".xslt"] = Xml, [".wsdl"] = Xml,
        // An SVG is drawn by nothing in WPF, so it opens as the XML it is.
        [".svg"] = Xml with { Label = "SVG", Icon = "Asset" },
        [".json"] = Json,
        [".js"] = Script, [".mjs"] = Script,
        [".html"] = Html, [".htm"] = Html,
        [".css"] = new("CSS", "CSS", Highlighting: "CSS"),
        [".ps1"] = PowerShell, [".psm1"] = PowerShell, [".psd1"] = PowerShell,
        [".yml"] = Yaml, [".yaml"] = Yaml,
        [".editorconfig"] = new("EditorConfig", "EditorConfig", Comment: "#"),

        [".md"] = Markdown, [".markdown"] = Markdown,
        [".csv"] = new("CSV", "CSV", Preview: PreviewKind.Table),
        [".tsv"] = new("TSV", "TSV", Preview: PreviewKind.Table),

        [".png"] = Image, [".bmp"] = Image, [".dib"] = Image, [".jpg"] = Image, [".jpeg"] = Image, [".jfif"] = Image, [".gif"] = Image, [".ico"] = Image, [".tif"] = Image, [".tiff"] = Image, [".webp"] = Image,
        [".ttf"] = Font, [".otf"] = Font, [".woff"] = Font, [".woff2"] = Font,
        [".dll"] = Binary, [".exe"] = Binary, [".pdb"] = Binary, [".zip"] = Binary, [".7z"] = Binary, [".nupkg"] = Binary, [".snupkg"] = Binary,
        [".pdf"] = Binary, [".docx"] = Binary, [".xlsx"] = Binary, [".pptx"] = Binary
    };

    /// <summary>
    /// Knows the files that this table doesn't. Null until extensions run.
    /// </summary>
    public static IFileTypeSource? Others { get; set; }

    /// <summary>The type of a file name or path, judged by its extension.</summary>
    public static FileType For(string? path)
    {
        if (!Types.TryGetValue(Path.GetExtension(path ?? ""), out var type))
        {
            return Others?.Find(path ?? "") ?? PlainText;
        }

        // For a few files only the colors are missing.
        return type is { Highlighting: null, Opening: FileOpening.Text, Preview: PreviewKind.None } && Others?.Find(path ?? "") is { Highlighting: { } highlighting }
            ? type with { Highlighting = highlighting }
            : type;
    }

    /// <summary>Filters for the Open file dialog, the most likely first.</summary>
    public static string OpenFilter { get; } = string.Join('|',
        Filter("Source and project files", "*.cs", "*.xaml", "*.csproj", "*.sln", "*.slnx", "*.props", "*.targets", "*.xml", "*.json", "*.config", "*.resx", "*.sql", "*.md", "*.csv", "*.txt"),
        Filter("Solutions and projects", "*.sln", "*.slnx", "*.slnf", "*.csproj", "*.props", "*.targets"),
        Filter("Images", [.. Types.Where(type => type.Value.Opening == FileOpening.Image).Select(type => "*" + type.Key)]),
        Filter("Markdown and tables", [.. Types.Where(type => type.Value.Preview != PreviewKind.None).Select(type => "*" + type.Key)]),
        "All files|*.*");
    private static string Filter(string name, params string[] patterns) => name + "|" + string.Join(';', patterns);
}
