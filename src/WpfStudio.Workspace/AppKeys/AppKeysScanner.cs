using System.Globalization;

namespace WpfStudio.Workspace.AppKeys;

/// <summary>A WPF project to read keys from: its name, its project file, and its XAML and C# files.</summary>
public sealed record AppKeysSource(string Name, string ProjectPath, IReadOnlyList<string> Files);

/// <summary>
/// Builds the keyboard map of the solution's WPF projects. It reads each project's XAML and C# files through the given reader
/// (open documents as they are in the editor), scans them, and puts each project's scans together. Reading stops after
/// <c>mostFiles</c> files and leaves out files larger than <see cref="MostFileCharacters"/>, saying so in the notes.
/// </summary>
public static class AppKeysScanner
{
    public const int DefaultMostFiles = 4000;
    public const int MostFileCharacters = 2_000_000;
    public const int MostRows = 20_000;
    public const int MostFindings = 5_000;

    /// <summary>Whether a file is one the map reads: XAML and C# that is not generated or in bin and obj.</summary>
    public static bool IsSourceFile(string path)
    {
        var normalized = path.Replace('\\', '/');
        if (normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase) || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)) return false;
        if (normalized.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) return true;
        return normalized.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !normalized.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            && !normalized.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) && !normalized.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<AppKeysMap> ScanAsync(IReadOnlyList<AppKeysSource> projects, Func<string, CancellationToken, Task<string?>> read,
        CancellationToken token, int mostFiles = DefaultMostFiles, IProgress<string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        var notes = new List<string>();
        var truncated = false;
        var rows = new List<AppKeysBinding>();
        var findings = new List<AppKeysFinding>();
        var roots = new List<AppKeysRoot>();
        var keyless = new List<AppKeysRoot>();
        var budget = Math.Max(0, mostFiles);
        var unread = 0;
        var large = 0;
        foreach (var project in projects)
        {
            token.ThrowIfCancellationRequested();
            var xaml = new List<AppKeysFileScan>();
            var code = new List<AppKeysFileScan>();
            var files = project.Files.Where(IsSourceFile).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
            for (var i = 0; i < files.Count; i++)
            {
                if (budget == 0)
                {
                    truncated = true;
                    notes.Add($"{project.Name}: read {i.ToString(CultureInfo.InvariantCulture)} of {files.Count.ToString(CultureInfo.InvariantCulture)} files; the rest were left out, as were later projects.");
                    break;
                }
                budget--;
                var path = files[i];
                progress?.Report($"Reading {System.IO.Path.GetFileName(path)} ({project.Name})");
                var text = await read(path, token).ConfigureAwait(false);
                if (text is null)
                {
                    unread++;
                    continue;
                }
                if (text.Length > MostFileCharacters)
                {
                    large++;
                    continue;
                }
                if (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) xaml.Add(AppKeysXamlScanner.Scan(path, text, token));
                else code.Add(AppKeysCodeScanner.Scan(path, text, token));
            }
            var analyzer = AppKeysAnalyzer.ForProject(project.ProjectPath, xaml, code, token);
            rows.AddRange(analyzer.Rows);
            findings.AddRange(analyzer.Findings);
            var used = analyzer.Rows.Select(row => row.RootKey).ToHashSet(StringComparer.Ordinal);
            roots.AddRange(analyzer.Roots.Where(root => used.Contains(root.Key)));
            keyless.AddRange(analyzer.Roots.Where(root => !used.Contains(root.Key) && root.Controls.Count > 0));
            if (budget == 0 && truncated) break;
        }
        if (unread > 0) notes.Add($"{unread.ToString(CultureInfo.InvariantCulture)} file(s) could not be read.");
        if (large > 0) notes.Add($"{large.ToString(CultureInfo.InvariantCulture)} file(s) over {MostFileCharacters.ToString(CultureInfo.InvariantCulture)} characters were left out.");
        if (rows.Count > MostRows)
        {
            truncated = true;
            notes.Add($"Only the first {MostRows.ToString(CultureInfo.InvariantCulture)} of {rows.Count.ToString(CultureInfo.InvariantCulture)} keys are listed.");
        }
        if (findings.Count > MostFindings)
        {
            truncated = true;
            notes.Add($"Only the first {MostFindings.ToString(CultureInfo.InvariantCulture)} of {findings.Count.ToString(CultureInfo.InvariantCulture)} problems are listed.");
        }
        var sortedRows = rows.OrderBy(row => row.GestureText, Comparer<string>.Create(AppKeysGestureText.CompareNatural)).ThenBy(row => row.Kind)
            .ThenBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Start).Take(MostRows).ToList();
        var sortedFindings = findings.OrderBy(finding => Rank(finding.Severity)).ThenBy(finding => finding.Path, StringComparer.OrdinalIgnoreCase).ThenBy(finding => finding.Start)
            .Take(MostFindings).ToList();
        var listed = projects.Select(project => new AppKeysProject(project.Name, project.ProjectPath)).ToList();
        return new(listed, roots.OrderBy(root => root.Name, StringComparer.OrdinalIgnoreCase).ToList(), sortedRows, sortedFindings, notes, truncated)
        {
            RootsWithoutKeys = keyless,
        };
    }

    /// <summary>Errors first, then warnings, then the rest.</summary>
    public static int Rank(string severity) => severity switch { "Error" => 0, "Warning" => 1, _ => 2 };
}
