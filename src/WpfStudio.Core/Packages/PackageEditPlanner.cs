using System.Text.RegularExpressions;

namespace WpfStudio.Core.Packages;

/// <summary>Whether a project's versions live in Directory.Packages.props, and which one (the nearest, even when not switched on).</summary>
public sealed record CentralPackageInfo(bool IsEnabled, string? PropsPath);

/// <summary>A package and the version a project should get.</summary>
public sealed record PackageVersionChange(string ProjectPath, string PackageId, string Version);

/// <summary>One file of a plan: its text now and after the change, with a line per package for the change review.</summary>
public sealed record PlannedFileEdit(string Path, string Before, string After, string Summary);

/// <summary>The files a package operation changes, and what it left alone and why.</summary>
public sealed record PackageEditPlan(IReadOnlyList<PlannedFileEdit> Files, IReadOnlyList<string> Skipped)
{
    public bool IsEmpty => Files.Count == 0;
}

/// <summary>Finds central package management the way NuGet's targets do: the property, set in the project or in the props files above it.</summary>
public static partial class CentralPackageManagement
{
    public const string PropsFileName = "Directory.Packages.props";

    /// <param name="readText">The text of a file, or null when it does not exist.</param>
    public static CentralPackageInfo Detect(string projectPath, Func<string, string?> readText)
    {
        var props = FindAbove(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, PropsFileName, readText).FirstOrDefault();
        // The project's own setting wins, then Directory.Packages.props, then Directory.Build.props (MSBuild imports that one first).
        var value = Setting(readText(projectPath));
        if (value is null && props is not null) value = Setting(readText(props));
        if (value is null)
            foreach (var build in ImportedAbove(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, "Directory.Build.props", readText))
                if ((value = Setting(readText(build))) is not null) break;
        return new(value == true && props is not null, props);
    }

    /// <summary>
    /// The files of this name that apply to a project in the folder: MSBuild imports only the nearest one, so a file further up counts
    /// only while the one below it mentions the name (imports it, usually through GetPathOfFileAbove). Nearest first.
    /// </summary>
    public static IEnumerable<string> ImportedAbove(string directory, string fileName, Func<string, string?> readText)
    {
        foreach (var file in FindAbove(directory, fileName, readText))
        {
            yield return file;
            if (readText(file) is not { } text || !text.Contains(fileName, StringComparison.OrdinalIgnoreCase)) yield break;
        }
    }

    /// <summary>Every file of this name in the folder and the folders above it, nearest first.</summary>
    public static IEnumerable<string> FindAbove(string directory, string fileName, Func<string, string?> readText)
    {
        for (var current = directory; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            var candidate = Path.Combine(current, fileName);
            if (readText(candidate) is not null) yield return candidate;
        }
    }

    internal static bool? Setting(string? text) => text is null ? null
        : SettingRegex().Matches(text).LastOrDefault() is { } match ? match.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase) : null;

    [GeneratedRegex(@"<ManagePackageVersionsCentrally(?:\s[^>]*)?>\s*(true|false)\s*</ManagePackageVersionsCentrally>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SettingRegex();
}

/// <summary>
/// Plans the text edits of a package operation before anything is written, so the whole operation is one reviewed change. Every edit
/// goes to the file that decides the version: the project's VersionOverride or Version, else its Directory.Packages.props under central
/// management, else a Directory.Build.props that declares the reference. Several edits to one file accumulate.
/// </summary>
/// <param name="readText">The text of a file, or null when it does not exist. Called off the UI thread.</param>
public sealed class PackageEditPlanner(Func<string, string?> readText)
{
    private readonly Dictionary<string, (string Before, string Text, List<string> Lines)> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Path, string Id), string> _central = [];
    private readonly Dictionary<string, string?> _originals = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _skipped = [];

    /// <summary>Sets each package's version where it is decided. A shared central version chosen twice keeps the first choice.</summary>
    public PackageEditPlan SetVersions(IEnumerable<PackageVersionChange> changes)
    {
        foreach (var change in changes) SetVersion(change);
        return Plan();
    }

    /// <summary>
    /// Makes each package a direct reference of the project at the version, which overrides the version another package brings in. Under
    /// central management the project gets a reference without a version and Directory.Packages.props the version.
    /// </summary>
    public PackageEditPlan AddDirectReferences(IEnumerable<PackageVersionChange> additions)
    {
        foreach (var addition in additions)
        {
            if (Read(addition.ProjectPath) is not { } project)
            {
                _skipped.Add($"{Path.GetFileName(addition.ProjectPath)} could not be read.");
                continue;
            }
            var central = CentralPackageManagement.Detect(addition.ProjectPath, Read);
            if (central is { IsEnabled: true, PropsPath: { } props })
            {
                if (!PackageReferenceText.HasReference(project, addition.PackageId))
                    Write(addition.ProjectPath, PackageReferenceText.AddReference(project, addition.PackageId, null), $"Add a reference to {addition.PackageId}");
                if (Read(props) is { } propsText && !PackageReferenceText.HasCentralVersion(propsText, addition.PackageId))
                {
                    if (_central.TryAdd((props, addition.PackageId.ToUpperInvariant()), addition.Version))
                        Write(props, PackageReferenceText.AddCentralVersion(propsText, addition.PackageId, addition.Version), $"{addition.PackageId} {addition.Version} (new central version)");
                }
                else SetVersion(addition);
            }
            else if (PackageReferenceText.HasReference(project, addition.PackageId)) SetVersion(addition);
            else Write(addition.ProjectPath, PackageReferenceText.AddReference(project, addition.PackageId, addition.Version), $"Add {addition.PackageId} {addition.Version}");
        }
        return Plan();
    }

    /// <summary>
    /// Moves every version of the projects into a new Directory.Packages.props at <paramref name="propsPath"/>. Refuses, with an empty
    /// plan and the reasons, when that file exists, a project already uses central management, a package is at two versions, or a version
    /// is computed (a property, a range, a condition), which central management would reject on the reference.
    /// </summary>
    public PackageEditPlan ConvertToCentral(IReadOnlyList<string> projectPaths, string propsPath)
    {
        if (Read(propsPath) is not null) return Refuse($"{propsPath} already exists. Add the remaining versions to it by hand.");
        var versions = new SortedDictionary<string, (string Id, HashSet<string> Versions, List<string> Projects)>(StringComparer.OrdinalIgnoreCase);
        var newLine = "\n";
        var propsDirectory = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Path.GetFullPath(propsPath))!) + Path.DirectorySeparatorChar;
        foreach (var project in projectPaths)
        {
            if (Read(project) is not { } text) return Refuse($"{Path.GetFileName(project)} could not be read.");
            // NuGet only imports a Directory.Packages.props from the project's folder or above it.
            if (!Path.GetFullPath(project).StartsWith(propsDirectory, StringComparison.OrdinalIgnoreCase))
                return Refuse($"{Path.GetFileName(project)} is outside {Path.GetDirectoryName(propsDirectory)}, so the new {CentralPackageManagement.PropsFileName} would not apply to it. Nothing was changed; central management for this solution needs a props file in a folder above every project, set up by hand.");
            var central = CentralPackageManagement.Detect(project, Read);
            if (central.IsEnabled) return Refuse($"{Path.GetFileName(project)} already uses central package management.");
            // The project's own setting wins over the new file, and a nearer props file is imported instead of it: either would leave the
            // references without versions and without central ones.
            if (CentralPackageManagement.Setting(text) == false)
                return Refuse($"{Path.GetFileName(project)} turns central package management off itself. Remove its ManagePackageVersionsCentrally setting, then convert again.");
            if (central.PropsPath is { } nearer && !string.Equals(Path.GetFullPath(nearer), Path.GetFullPath(propsPath), StringComparison.OrdinalIgnoreCase))
                return Refuse($"{Path.GetFileName(project)} would use {nearer} instead of the new file. Convert from that folder instead.");
            // A version on a reference in a Directory.Build.props would stop every restore (NU1008); conversion does not move those.
            foreach (var build in CentralPackageManagement.ImportedAbove(Path.GetDirectoryName(Path.GetFullPath(project))!, "Directory.Build.props", Read))
                if (PackageReferenceText.ReferencesWithVersions(Read(build)!) is { Count: > 0 } ids)
                    return Refuse($"{build} sets the version of {string.Join(", ", ids)} on a PackageReference. Move it to a PackageVersion by hand, then convert again.");
            if (text.Contains("\r\n", StringComparison.Ordinal)) newLine = "\r\n";
            foreach (var package in PackageReferenceText.ReadReferences(text).Where(p => p.Version is not null && p.Condition is null && !p.HasVersionElement && PackageVersions.IsExact(p.Version)))
            {
                if (!versions.TryGetValue(package.Id, out var entry)) versions[package.Id] = entry = (package.Id, new(StringComparer.OrdinalIgnoreCase), []);
                entry.Versions.Add(package.Version!);
                entry.Projects.Add(Path.GetFileNameWithoutExtension(project));
            }
        }
        var conflicts = versions.Values.Where(entry => entry.Versions.Count > 1).ToArray();
        if (conflicts.Length > 0)
            return Refuse(conflicts.Select(entry => $"{entry.Id} is at {string.Join(" and ", entry.Versions.OrderBy(v => v, PackageVersions.Comparer))}. Consolidate it first on the Consolidate tab.").ToArray());
        var edits = projectPaths.Select(project => (Project: project, Edit: PackageReferenceText.RemoveReferenceVersions(Read(project)!, Path.GetFileName(project)))).ToArray();
        // Central management refuses a Version on a PackageReference (NU1008), so a version that cannot be moved stops the conversion.
        if (edits.SelectMany(e => e.Edit.Skipped).ToArray() is { Length: > 0 } unmovable)
            return Refuse([.. unmovable, "Move these versions by hand, or make them plain versions, then convert again."]);
        if (versions.Count == 0) return Refuse("The projects have no package versions to move.");
        foreach (var (project, edit) in edits.Where(e => e.Edit.Changes > 0))
            Write(project, edit.Text, $"Move {edit.Changes} version{(edit.Changes == 1 ? "" : "s")} to {CentralPackageManagement.PropsFileName}");
        var lines = versions.Values.Select(entry => $"    <PackageVersion Include=\"{entry.Id}\" Version=\"{entry.Versions.Single()}\" />");
        var props = string.Join(newLine, ["<Project>", "  <PropertyGroup>", "    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>", "  </PropertyGroup>", "  <ItemGroup>", .. lines, "  </ItemGroup>", "</Project>", ""]);
        _files[Path.GetFullPath(propsPath)] = ("", props, [$"{versions.Count} central version{(versions.Count == 1 ? "" : "s")}"]);
        return Plan();
    }

    private void SetVersion(PackageVersionChange change)
    {
        var projectName = Path.GetFileName(change.ProjectPath);
        if (Read(change.ProjectPath) is not { } project)
        {
            _skipped.Add($"{projectName} could not be read.");
            return;
        }
        var edit = PackageReferenceText.SetReferenceVersion(project, projectName, change.PackageId, change.Version);
        if (edit.Found > 0)
        {
            Apply(change.ProjectPath, edit, change);
            return;
        }
        var central = CentralPackageManagement.Detect(change.ProjectPath, Read);
        if (central.IsEnabled)
            foreach (var props in CentralPackageManagement.ImportedAbove(Path.GetDirectoryName(central.PropsPath!)!, CentralPackageManagement.PropsFileName, Read))
            {
                if (Read(props) is not { } text || !PackageReferenceText.HasCentralVersion(text, change.PackageId)) continue;
                var key = (props, change.PackageId.ToUpperInvariant());
                if (_central.TryGetValue(key, out var chosen))
                {
                    if (!PackageVersions.AreEqual(chosen, change.Version))
                        _skipped.Add($"{change.PackageId} in {projectName} shares its central version with another project, which is set to {chosen}.");
                    return;
                }
                _central[key] = change.Version;
                Apply(props, PackageReferenceText.SetCentralVersion(text, Path.GetFileName(props), change.PackageId, change.Version), change);
                return;
            }
        foreach (var build in CentralPackageManagement.ImportedAbove(Path.GetDirectoryName(Path.GetFullPath(change.ProjectPath))!, "Directory.Build.props", Read))
        {
            var buildEdit = PackageReferenceText.SetReferenceVersion(Read(build)!, Path.GetFileName(build), change.PackageId, change.Version);
            if (buildEdit.Found > 0)
            {
                Apply(build, buildEdit, change);
                return;
            }
        }
        _skipped.Add($"{change.PackageId} in {projectName}: no version was found to change. It may be set in an imported file; change it there.");
    }

    private void Apply(string path, PackageTextEdit edit, PackageVersionChange change)
    {
        _skipped.AddRange(edit.Skipped.Where(reason => !_skipped.Contains(reason)));
        if (edit.Changes > 0) Write(path, edit.Text, $"{change.PackageId} → {change.Version}");
    }

    private string? Read(string path)
    {
        path = Path.GetFullPath(path);
        if (_files.TryGetValue(path, out var file)) return file.Text;
        return Original(path);
    }

    /// <summary>Each file is read from disk once, so the text an edit was computed from is the Before the write checks against.</summary>
    private string? Original(string path)
    {
        if (!_originals.TryGetValue(path, out var text)) _originals[path] = text = readText(path);
        return text;
    }

    private void Write(string path, string text, string line)
    {
        path = Path.GetFullPath(path);
        if (_files.TryGetValue(path, out var file))
        {
            file.Lines.Add(line);
            _files[path] = (file.Before, text, file.Lines);
        }
        else _files[path] = (Original(path) ?? "", text, [line]);
    }

    private PackageEditPlan Refuse(params string[] reasons)
    {
        _skipped.AddRange(reasons);
        return new([], _skipped.ToArray());
    }

    private PackageEditPlan Plan() => new(_files.Where(pair => pair.Value.Before != pair.Value.Text)
        .Select(pair => new PlannedFileEdit(pair.Key, pair.Value.Before, pair.Value.Text, string.Join("; ", pair.Value.Lines.Distinct()))).ToArray(), _skipped.ToArray());
}
