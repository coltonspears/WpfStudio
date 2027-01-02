using System.IO;

namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// The names that Visual Studio has for kinds of text.
/// </summary>
internal static class ContentKinds
{
    private const string Plain = "plaintext";

    /// <summary>
    /// The kinds that the editor itself knows, without any files.
    /// </summary>
    public static IReadOnlyList<ContentKind> BuiltIn { get; } =
    [
        new("text", ""),
        new("code", "text"),
        new(Plain, "text", ".txt", ".log"),
    ];

    /// <summary>
    /// The kinds that extensions expect of languages.
    /// </summary>
    public static IReadOnlyList<ContentKind> Languages { get; } =
    [
        new("Roslyn Languages", "code"),
        new("CSharp", "Roslyn Languages", ".cs", ".csx"),
        new("Basic", "Roslyn Languages", ".vb"),
        new("F#", "code", ".fs", ".fsx", ".fsi"),
        new("XML", "code", ".xml", ".csproj", ".vbproj", ".fsproj", ".props", ".targets", ".config", ".resx", ".manifest", ".vsixmanifest", ".nuspec", ".slnx", ".ruleset", ".settings", ".xsd", ".xslt"),
        new("XAML", "XML", ".xaml", ".axaml"),
        new("JSON", "code", ".json"),
        new("markdown", "code", ".md", ".markdown"),
        new("HTML", "code", ".html", ".htm"),
        new("Razor", "HTML", ".razor", ".cshtml"),
        new("css", "code", ".css"),
        new("SCSS", "css", ".scss"),
        new("LESS", "css", ".less"),
        new("JavaScript", "code", ".js", ".mjs", ".cjs", ".jsx"),
        new("TypeScript", "JavaScript", ".ts", ".tsx"),
        new("SQL", "code", ".sql"),
        new("yaml", "code", ".yml", ".yaml"),
        new("PowerShell", "code", ".ps1", ".psm1", ".psd1"),
        new("C/C++", "code", ".c", ".cpp", ".h", ".hpp"),
        new("Output", "text"),
        new("BuildOutput", "Output"),
    ];

    /// <summary>
    /// Whether a file is of a kind.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="kind">The kind, such as CSharp.</param>
    public static bool Is(string path, string kind) => Of(path).Contains(kind, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The kinds of a file: its own first, then those that include it.
    /// </summary>
    /// <param name="path">The file.</param>
    public static IEnumerable<string> Of(string path)
    {
        for (var kind = KindOf(path); kind is not null; kind = Find(kind.Base))
        {
            yield return kind.Name;
        }
    }

    /// <summary>
    /// The kind that describes a file best.
    /// </summary>
    /// <param name="path">The file.</param>
    public static string NameOf(string path) => KindOf(path)?.Name ?? Plain;

    /// <summary>
    /// Whether a kind is one of those that are there without any extension.
    /// </summary>
    /// <param name="name">Its name.</param>
    public static bool IsKnown(string name) => Find(name) is not null;

    private static ContentKind? KindOf(string path)
    {
        var extension = Path.GetExtension(path);

        return Languages.FirstOrDefault(kind => kind.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) ?? Find(Plain);
    }

    private static ContentKind? Find(string name) => Languages.Concat(BuiltIn).FirstOrDefault(kind => kind.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
