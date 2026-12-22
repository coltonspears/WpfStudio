using System.Text.Json;

namespace WpfStudio.Core.Projects.Dependencies;

/// <summary>
/// Reads a project's <c>project.assets.json</c> as a stream: the graphs, which package files are analyzers, and which references
/// the project makes itself. The long file lists of each package are scanned and dropped, never kept, so memory follows the
/// number of packages and not the size of the file. Format versions 3 and 4 are both read.
/// </summary>
public static class DependencyAssetsReader
{
    /// <summary>Reads the file. Throws <see cref="IOException"/> when it cannot be read and <see cref="InvalidDataException"/> when it is no restore file.</summary>
    public static DependencyAssets Read(string path, CancellationToken cancellationToken = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        return Read(stream, cancellationToken);
    }

    public static DependencyAssets Read(Stream stream, CancellationToken cancellationToken = default)
    {
        try
        {
            using var json = new DependencyJsonStream(stream, cancellationToken);
            return ReadDocument(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The restore file is not valid JSON: " + exception.Message, exception);
        }
    }

    private sealed class TargetLibrary
    {
        public required string Name, Version;
        public string Type = "package";
        public List<string> Dependencies = [], Compile = [], Build = [];
        public bool Runtime, Content, Native, Framework;
    }

    private sealed record LibraryInfo(string? Type, string? Path, bool Analyzers);
    private sealed record AliasInfo(string Alias, string? Framework, Dictionary<string, bool> Implicit, List<string> ProjectReferences);

    private static DependencyAssets ReadDocument(DependencyJsonStream json)
    {
        if (!json.Read() || json.TokenType != JsonTokenType.StartObject) throw new InvalidDataException("The restore file does not start with an object.");
        int version = 0;
        string? projectPath = null, projectName = null;
        var targets = new List<(string Key, List<TargetLibrary> Libraries)>();
        var libraries = new Dictionary<string, LibraryInfo>(StringComparer.OrdinalIgnoreCase);
        var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var folders = new List<string>();
        var aliases = new Dictionary<string, AliasInfo>(StringComparer.OrdinalIgnoreCase);
        json.Properties(name =>
        {
            switch (name)
            {
                case "version":
                    if (json.TokenType == JsonTokenType.Number && int.TryParse(json.Text, System.Globalization.CultureInfo.InvariantCulture, out var number)) version = number; else json.Skip();
                    break;
                case "targets":
                    json.Properties(key =>
                    {
                        // A runtime-specific graph repeats its framework's with the runtime's own files.
                        if (key.Contains('/', StringComparison.Ordinal))
                        {
                            json.Skip();
                            return;
                        }
                        var list = new List<TargetLibrary>();
                        json.Properties(library => list.Add(ReadTargetLibrary(json, library)));
                        targets.Add((key, list));
                    });
                    break;
                case "libraries":
                    json.Properties(key => libraries[key] = ReadLibrary(json));
                    break;
                case "projectFileDependencyGroups":
                    json.Properties(key => groups[key] = json.Strings());
                    break;
                case "packageFolders":
                    folders.AddRange(json.Names());
                    break;
                case "project":
                    json.Properties(section =>
                    {
                        if (section == "restore") ReadRestore(json, aliases, ref projectPath, ref projectName);
                        else if (section == "frameworks") ReadFrameworks(json, aliases);
                        else json.Skip();
                    });
                    break;
                default:
                    json.Skip();
                    break;
            }
        });
        return new DependencyAssets
        {
            Version = version, ProjectPath = projectPath, ProjectName = projectName, PackageFolders = folders,
            Targets = targets.Select(target => BuildTarget(target.Key, target.Libraries, libraries, groups, aliases, projectPath)).ToArray(),
        };
    }

    private static TargetLibrary ReadTargetLibrary(DependencyJsonStream json, string key)
    {
        var slash = key.IndexOf('/', StringComparison.Ordinal);
        var library = new TargetLibrary { Name = slash < 0 ? key : key[..slash], Version = slash < 0 ? "" : key[(slash + 1)..] };
        json.Properties(property =>
        {
            switch (property)
            {
                case "type":
                    library.Type = json.String() ?? library.Type;
                    break;
                case "dependencies":
                    library.Dependencies.AddRange(json.Names());
                    break;
                case "compile":
                    library.Compile.AddRange(json.Names().Where(IsAsset));
                    break;
                case "runtime":
                    library.Runtime |= json.Names().Any(IsAsset);
                    break;
                case "build" or "buildMultiTargeting":
                    library.Build.AddRange(json.Names().Where(IsAsset));
                    break;
                case "contentFiles":
                    library.Content |= json.Names().Any(IsAsset);
                    break;
                case "native" or "runtimeTargets":
                    library.Native |= json.Names().Any(IsAsset);
                    break;
                case "frameworkReferences" or "frameworkAssemblies":
                    library.Framework |= json.TokenType == JsonTokenType.StartArray ? json.Strings().Count > 0 : json.Names().Count > 0;
                    break;
                default:
                    json.Skip();
                    break;
            }
        });
        return library;
    }

    /// <summary>A folder a package has for a framework it adds nothing to is marked by an empty file named <c>_._</c>.</summary>
    private static bool IsAsset(string path) => DependencyNames.FileName(path) != "_._";

    private static LibraryInfo ReadLibrary(DependencyJsonStream json)
    {
        string? type = null, path = null, project = null;
        bool analyzers = false;
        json.Properties(property =>
        {
            switch (property)
            {
                case "type":
                    type = json.String();
                    break;
                case "path":
                    path = json.String();
                    break;
                case "msbuildProject":
                    project = json.String();
                    break;
                case "files":
                    // The longest part of the file: only whether any of it is an analyzer is kept.
                    json.Elements(() =>
                    {
                        if (json.TokenType == JsonTokenType.String && json.Text is { } file && file.StartsWith("analyzers/", StringComparison.OrdinalIgnoreCase)
                            && file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) analyzers = true;
                        else json.Skip();
                    });
                    break;
                default:
                    json.Skip();
                    break;
            }
        });
        return new(type, project ?? path, analyzers);
    }

    private static void ReadRestore(DependencyJsonStream json, Dictionary<string, AliasInfo> aliases, ref string? projectPath, ref string? projectName)
    {
        string? path = null, name = null;
        json.Properties(property =>
        {
            switch (property)
            {
                case "projectPath":
                    path = json.String();
                    break;
                case "projectName":
                    name = json.String();
                    break;
                case "frameworks":
                    json.Properties(alias =>
                    {
                        var info = Alias(aliases, alias);
                        json.Properties(entry =>
                        {
                            if (entry == "projectReferences") info.ProjectReferences.AddRange(json.Names());
                            else json.Skip();
                        });
                    });
                    break;
                default:
                    json.Skip();
                    break;
            }
        });
        projectPath = path;
        projectName = name;
    }

    private static void ReadFrameworks(DependencyJsonStream json, Dictionary<string, AliasInfo> aliases)
    {
        json.Properties(alias =>
        {
            var info = Alias(aliases, alias);
            json.Properties(entry =>
            {
                switch (entry)
                {
                    case "framework":
                        aliases[alias] = info = info with { Framework = json.String() };
                        break;
                    case "dependencies":
                        json.Properties(package =>
                        {
                            bool automatic = false;
                            json.Properties(field =>
                            {
                                if (field == "autoReferenced" && json.TokenType == JsonTokenType.True) automatic = true;
                                else json.Skip();
                            });
                            info.Implicit[package] = automatic;
                        });
                        break;
                    default:
                        json.Skip();
                        break;
                }
            });
        });
    }

    private static AliasInfo Alias(Dictionary<string, AliasInfo> aliases, string alias)
    {
        if (!aliases.TryGetValue(alias, out var info)) aliases[alias] = info = new(alias, null, new(StringComparer.OrdinalIgnoreCase), []);
        return info;
    }

    private static DependencyTarget BuildTarget(string key, List<TargetLibrary> listed, Dictionary<string, LibraryInfo> libraries,
        Dictionary<string, List<string>> groups, Dictionary<string, AliasInfo> aliases, string? projectPath)
    {
        // Format 4 names a graph after its alias; format 3 after the framework, which the alias's own framework or short name matches.
        var alias = aliases.GetValueOrDefault(key)
            ?? aliases.Values.FirstOrDefault(info => info.Framework is { } framework && string.Equals(framework, key, StringComparison.OrdinalIgnoreCase))
            ?? aliases.Values.FirstOrDefault(info => DependencyNames.SameFramework(key, info.Framework ?? info.Alias))
            ?? (aliases.Count == 1 ? aliases.Values.First() : null);
        var built = listed.Select(item =>
        {
            var info = libraries.GetValueOrDefault(item.Name + "/" + item.Version);
            var type = info?.Type ?? item.Type;
            bool project = string.Equals(type, "project", StringComparison.OrdinalIgnoreCase);
            return new DependencyLibrary
            {
                Name = item.Name, Version = item.Version, Type = type, Dependencies = item.Dependencies, CompileAssets = item.Compile,
                HasRuntimeAssets = item.Runtime, BuildAssets = item.Build, HasContentFiles = item.Content, HasNativeAssets = item.Native,
                HasFrameworkReferences = item.Framework, HasAnalyzers = info?.Analyzers == true, Path = info?.Path,
                ProjectPath = project && info?.Path is { } relative && projectPath is not null ? DependencyNames.Resolve(projectPath, relative) : null,
            };
        }).ToList();
        var byName = built.ToDictionary(library => library.Name, StringComparer.OrdinalIgnoreCase);
        var group = groups.GetValueOrDefault(key) ?? groups.FirstOrDefault(pair => DependencyNames.SameFramework(pair.Key, key)).Value ?? [];
        var direct = new List<DependencyDirectReference>();
        foreach (var entry in group)
        {
            // Entries read "Newtonsoft.Json >= 13.0.1"; the name is everything before the first space.
            var space = entry.IndexOf(' ', StringComparison.Ordinal);
            var name = (space < 0 ? entry : entry[..space]).Trim();
            if (name.Length == 0 || direct.Any(reference => string.Equals(reference.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            var library = byName.GetValueOrDefault(name);
            var range = space < 0 ? null : entry[(space + 1)..].Trim();
            bool isProject = library?.IsProject == true
                || alias?.ProjectReferences.Any(path => string.Equals(System.IO.Path.GetFileNameWithoutExtension(DependencyNames.FileName(path)), name, StringComparison.OrdinalIgnoreCase)) == true;
            direct.Add(new(name, isProject ? DependencyDirectReference.ProjectKind : DependencyDirectReference.PackageKind, range,
                alias?.Implicit.GetValueOrDefault(name) == true, library));
        }
        return new DependencyTarget(key, alias?.Alias ?? DependencyNames.ShortFramework(key), built, direct);
    }
}
