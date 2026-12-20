using System.Text.RegularExpressions;

namespace WpfStudio.Core.Projects;

/// <summary>A project template of the .NET SDK. <paramref name="ShortName"/> is what <c>dotnet new</c> takes.</summary>
public sealed record ProjectTemplate(string Name, string ShortName, string Tags = "")
{
    public override string ToString() => Name;
}

/// <summary>
/// The project templates <c>dotnet new</c> offers. The SDK prints them as a table whose columns have changed between
/// versions, so the table is read by where its headings stand rather than by a fixed layout.
/// </summary>
public static partial class DotNetTemplates
{
    /// <summary>What every SDK that builds WPF carries, for when the list cannot be read: these are offered instead.</summary>
    public static IReadOnlyList<ProjectTemplate> BuiltIn { get; } =
    [
        new("WPF Application", "wpf", "Common/WPF"),
        new("WPF Class Library", "wpflib", "Common/WPF"),
        new("WPF Custom Control Library", "wpfcustomcontrollib", "Common/WPF"),
        new("WPF User Control Library", "wpfusercontrollib", "Common/WPF"),
        new("Class Library", "classlib", "Common/Library"),
        new("Console App", "console", "Common/Console"),
        new("xUnit Test Project", "xunit", "Test/xUnit"),
        new("NUnit Test Project", "nunit", "Test/NUnit"),
        new("MSTest Test Project", "mstest", "Test/MSTest"),
        new("Worker Service", "worker", "Common/Worker/Web"),
    ];

    [GeneratedRegex(@"\S+(?: \S+)*")]
    private static partial Regex Heading();

    /// <summary>
    /// The C# project templates in the output of <c>dotnet new list</c> (or <c>dotnet new --list</c> of an older SDK), WPF
    /// first, then libraries, console and tests, then the rest by name. Empty when the text holds no such table.
    /// </summary>
    public static IReadOnlyList<ProjectTemplate> ParseList(string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n');
        // The heading line is the one above the rule of dashes; every SDK so far prints both.
        var rule = Array.FindIndex(lines, line => line.TrimEnd().Length > 10 && line.Trim().All(character => character is '-' or ' '));
        if (rule < 1) return [];
        var headings = Heading().Matches(lines[rule - 1]).Select(match => (Name: match.Value.Trim(), match.Index)).ToArray();
        int Column(params string[] names) => Array.FindIndex(headings, heading => names.Contains(heading.Name, StringComparer.OrdinalIgnoreCase));
        int name = Column("Template Name", "Templates"), shortName = Column("Short Name"), language = Column("Language"), type = Column("Type"), tags = Column("Tags");
        if (name < 0 || shortName < 0) return [];
        string Cell(string line, int column)
        {
            if (column < 0 || headings[column].Index >= line.Length) return "";
            var end = column + 1 < headings.Length ? Math.Min(headings[column + 1].Index, line.Length) : line.Length;
            return line[headings[column].Index..end].Trim();
        }
        var templates = new List<ProjectTemplate>();
        foreach (var line in lines.Skip(rule + 1))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (templates.Count > 0) break;
                continue;
            }
            var shortNames = Cell(line, shortName).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (shortNames.Length == 0 || Cell(line, name).Length == 0) continue;
            if (type >= 0 && !Cell(line, type).Equals("project", StringComparison.OrdinalIgnoreCase)) continue;
            // "[C#],F#,VB": the brackets mark the default. A template with no language column entry has only one form.
            var languages = Cell(line, language).Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (languages.Length > 0 && !languages.Contains("C#", StringComparer.OrdinalIgnoreCase)) continue;
            templates.Add(new(Cell(line, name), shortNames[0], Cell(line, tags)));
        }
        return templates.DistinctBy(template => template.ShortName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(Rank).ThenBy(template => template.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>The order a WPF developer reaches for them in.</summary>
    private static int Rank(ProjectTemplate template) => template.ShortName.ToLowerInvariant() switch
    {
        "wpf" => 0, "wpflib" => 1, "wpfusercontrollib" => 2, "wpfcustomcontrollib" => 3, "classlib" => 4, "console" => 5,
        "xunit" => 6, "nunit" => 7, "mstest" => 8, "worker" => 9, _ => 10
    };

    /// <summary>
    /// The target frameworks to offer for a new project, newest first: one for each major version of the installed SDKs
    /// and runtimes, since an SDK creates projects for the runtimes before it too. Previews count as their release.
    /// </summary>
    public static IReadOnlyList<string> TargetFrameworks(IEnumerable<string> sdkVersions, IEnumerable<string> runtimeVersions) =>
        sdkVersions.Concat(runtimeVersions).Select(version => int.TryParse(version.Split('.')[0], out var major) ? major : 0)
            .Where(major => major >= 5).Distinct().OrderByDescending(major => major).Select(major => $"net{major}.0").ToArray();

    /// <summary>The arguments of <c>dotnet new</c> for a project. <paramref name="framework"/> is left out when null, for the template's own default.</summary>
    public static IReadOnlyList<string> NewProjectArguments(string shortName, string name, string outputDirectory, string? framework)
    {
        var arguments = new List<string> { "new", shortName, "--name", name, "--output", outputDirectory };
        if (!string.IsNullOrWhiteSpace(framework))
        {
            arguments.Add("--framework");
            arguments.Add(framework);
        }
        return arguments;
    }
}

/// <summary>
/// The <c>dotnet</c> commands that change which projects a solution holds and which projects a project references.
/// Paths go as separate arguments, so a space in a folder name needs no quoting.
/// </summary>
public static class DotNetCommands
{
    public static IReadOnlyList<string> AddToSolution(string solutionPath, string projectPath) => ["sln", solutionPath, "add", projectPath];
    public static IReadOnlyList<string> RemoveFromSolution(string solutionPath, string projectPath) => ["sln", solutionPath, "remove", projectPath];
    public static IReadOnlyList<string> AddReference(string projectPath, IEnumerable<string> referencedProjects) => ["add", projectPath, "reference", .. referencedProjects];
    public static IReadOnlyList<string> RemoveReference(string projectPath, IEnumerable<string> referencedProjects) => ["remove", projectPath, "reference", .. referencedProjects];
    public static IReadOnlyList<string> NewSolution(string name, string outputDirectory) => ["new", "sln", "--name", name, "--output", outputDirectory];

    /// <summary>True for a workspace the CLI can add projects to: a <c>.sln</c> or <c>.slnx</c>. A project opened on its own has no solution to edit.</summary>
    public static bool IsSolution(string? workspacePath) =>
        Path.GetExtension(workspacePath ?? "").ToLowerInvariant() is ".sln" or ".slnx";
}
