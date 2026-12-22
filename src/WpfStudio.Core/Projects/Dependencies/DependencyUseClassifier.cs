using WpfStudio.Contracts;

namespace WpfStudio.Core.Projects.Dependencies;

/// <summary>What is known about whether a project needs one of its own references.</summary>
public enum DependencyVerdict
{
    /// <summary>Not looked at yet, or the check was stopped.</summary>
    NotChecked,
    Used,
    /// <summary>Nothing the compiler, the XAML or the build can see needs it. Use by reflection or by name at run time is not visible.</summary>
    AppearsUnused,
    /// <summary>It may be needed in a way that cannot be checked; the reason says which.</summary>
    CannotTell,
}

public sealed record DependencyFinding(DependencyVerdict Verdict, string Reason);

/// <summary>
/// Decides, for each reference a project makes itself, whether it is used, from the compiler's list of the references its code
/// really uses mapped back through the restore graph. A reference counts as used when one of its own assemblies is used, or one
/// of a package that only it brings in. It is called unused only when it adds nothing else the compiler cannot see the use of:
/// analyzers, build files, content, files used only at run time, framework references. Anything uncertain is "cannot tell".
/// </summary>
public static class DependencyUseClassifier
{
    public static IReadOnlyDictionary<string, DependencyFinding> Classify(DependencyTarget target, ProjectDependencyCompilationUse compilation)
    {
        var references = target.Direct.Where(reference => !reference.IsImplicit).ToArray();
        var findings = new Dictionary<string, DependencyFinding>(StringComparer.OrdinalIgnoreCase);
        string? blocker = !string.Equals(compilation.Language, "C#", StringComparison.OrdinalIgnoreCase)
            ? $"Only C# projects are checked, and this one is {compilation.Language}."
            : compilation.ErrorCount > 0
                ? $"The project has {Count(compilation.ErrorCount, "compiler error")}{(compilation.FirstError is { Length: > 0 } first ? $" ({first})" : "")}, so what it uses cannot be known. Fix them and refresh."
                : null;
        if (blocker is not null)
        {
            foreach (var reference in references) findings[reference.Name] = new(DependencyVerdict.CannotTell, blocker);
            return findings;
        }

        var owned = Owned(target, compilation.References);
        bool Uses(DependencyLibrary library) => owned.TryGetValue(library.Name, out var list) && list.Any(item => item.Used || item.InXaml);
        string How(DependencyLibrary library) => owned[library.Name].Any(item => item.Used) ? "Used by the project's code." : "Used by the project's XAML.";

        var roots = target.Direct;
        var closures = roots.ToDictionary(root => root.Name, root => target.Closure(root.Name), StringComparer.OrdinalIgnoreCase);
        var reach = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var closure in closures.Values)
            foreach (var name in closure) reach[name] = reach.GetValueOrDefault(name) + 1;
        IEnumerable<DependencyLibrary> Exclusive(DependencyDirectReference root) =>
            closures[root.Name].Where(name => reach[name] == 1).Select(target.Find).OfType<DependencyLibrary>();

        // References whose own assemblies, or those of packages only they bring in, are used: these stay.
        var kept = new HashSet<string>(roots.Where(root => root.IsImplicit).Select(root => root.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var reference in references)
        {
            if (reference.Library is not { } library)
            {
                findings[reference.Name] = new(DependencyVerdict.CannotTell, "It is not in the last restore. Restore the project and refresh.");
                continue;
            }
            if (Uses(library)) findings[reference.Name] = new(DependencyVerdict.Used, How(library));
            else if (Exclusive(reference).FirstOrDefault(item => item != library && Uses(item)) is { } through)
                findings[reference.Name] = new(DependencyVerdict.Used, $"Used through {through.Name}, which only it brings in.");
            else continue;
            kept.Add(reference.Name);
        }

        foreach (var reference in references.Where(reference => !findings.ContainsKey(reference.Name)))
        {
            var library = reference.Library!;
            // A used package that something else brings in too is safe to lose only while that something else stays.
            var alone = closures[reference.Name].Where(name => !string.Equals(name, reference.Name, StringComparison.OrdinalIgnoreCase))
                .Select(target.Find).OfType<DependencyLibrary>().Where(Uses)
                .FirstOrDefault(used => !kept.Any(other => closures.TryGetValue(other, out var closure) && closure.Contains(used.Name)));
            if (alone is not null)
            {
                var others = roots.Where(root => !string.Equals(root.Name, reference.Name, StringComparison.OrdinalIgnoreCase) && closures[root.Name].Contains(alone.Name))
                    .Select(root => root.Name).ToArray();
                findings[reference.Name] = new(DependencyVerdict.CannotTell,
                    $"It brings in {alone.Name}, which is used, and so {(others.Length == 1 ? "does" : "do")} {Join(others)}, which may be unused too. Remove one at a time.");
                continue;
            }
            findings[reference.Name] = Contribution(library, Exclusive(reference).ToArray())
                ?? (library.CompileAssets.Count > 0 && !owned.ContainsKey(library.Name)
                    ? new(DependencyVerdict.CannotTell, "Its assemblies are not among the compiler's references, so whether it is used cannot be seen.")
                    : compilation.XamlProblem is { Length: > 0 } problem
                        ? new(DependencyVerdict.CannotTell, "The project's XAML could not be read: " + problem)
                        : new(DependencyVerdict.AppearsUnused, compilation.XamlFiles > 0
                            ? "Neither the project's code nor its XAML uses its assemblies, and it adds nothing else to the build."
                            : "The project's code does not use its assemblies, and it adds nothing else to the build."));
        }
        return findings;
    }

    /// <summary>Why a reference may matter beyond what the compiler reports: something it or a package only it brings in adds to the build.</summary>
    private static DependencyFinding? Contribution(DependencyLibrary reference, IReadOnlyList<DependencyLibrary> brought)
    {
        string Whose(DependencyLibrary library) => library == reference ? "" : $" through {library.Name}";
        var all = brought.Contains(reference) ? brought : [reference, .. brought];
        if (all.FirstOrDefault(library => library.HasAnalyzers) is { } analyzers)
            return new(DependencyVerdict.CannotTell, $"It adds analyzers or source generators{Whose(analyzers)}, whose use the compiler does not report.");
        if (all.FirstOrDefault(library => library.BuildAssets.Count > 0) is { } build)
            return new(DependencyVerdict.CannotTell, $"It adds build files{Whose(build)} ({DependencyNames.FileName(build.BuildAssets[0])}), which can change how the project builds.");
        if (all.FirstOrDefault(library => library.HasContentFiles) is { } content)
            return new(DependencyVerdict.CannotTell, $"It adds content files{Whose(content)} to the project.");
        if (all.FirstOrDefault(library => library.HasNativeAssets || library.HasRuntimeAssets && library.CompileAssets.Count == 0) is { } runtime)
            return new(DependencyVerdict.CannotTell, $"It has files{Whose(runtime)} that are only used while the app runs, which the compiler cannot see.");
        if (all.FirstOrDefault(library => library.HasFrameworkReferences) is { } framework)
            return new(DependencyVerdict.CannotTell, $"It adds framework references{Whose(framework)} to the project.");
        return null;
    }

    /// <summary>The compiler's references that each package or project of the graph supplies, by its name.</summary>
    private static Dictionary<string, List<ProjectDependencyReferenceUse>> Owned(DependencyTarget target, IReadOnlyList<ProjectDependencyReferenceUse> references)
    {
        var owned = new Dictionary<string, List<ProjectDependencyReferenceUse>>(StringComparer.OrdinalIgnoreCase);
        var claimed = new HashSet<ProjectDependencyReferenceUse>(ReferenceEqualityComparer.Instance);
        void Claim(DependencyLibrary library, ProjectDependencyReferenceUse reference)
        {
            if (!owned.TryGetValue(library.Name, out var list)) owned[library.Name] = list = [];
            list.Add(reference);
            claimed.Add(reference);
        }
        var files = references.Where(reference => reference.Path is not null).Select(reference => (Reference: reference, Path: "/" + DependencyNames.Normalize(reference.Path!))).ToArray();
        foreach (var library in target.Libraries.Where(library => !library.IsProject && library.Path is not null))
            foreach (var asset in library.CompileAssets)
            {
                // A package's assemblies are under its folder in one of the package folders: compare the end of the path.
                var suffix = "/" + DependencyNames.Normalize(library.Path!).Trim('/') + "/" + DependencyNames.Normalize(asset);
                foreach (var (reference, _) in files.Where(file => file.Path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))) Claim(library, reference);
            }
        foreach (var library in target.Libraries.Where(library => library.IsProject))
        {
            var assemblies = library.CompileAssets.Select(asset => Path.GetFileNameWithoutExtension(DependencyNames.FileName(asset))).ToArray();
            foreach (var reference in references.Where(reference => !claimed.Contains(reference)
                && (DependencyNames.SamePath(reference.ProjectPath, library.ProjectPath)
                    || reference.ProjectPath is null && assemblies.Contains(reference.AssemblyName, StringComparer.OrdinalIgnoreCase))).ToArray())
                Claim(library, reference);
        }
        return owned;
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    private static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "nothing else",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
