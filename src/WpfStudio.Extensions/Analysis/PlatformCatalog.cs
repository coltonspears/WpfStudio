namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// What extensions find when they run in WpfStudio: .NET, WpfStudio's own libraries and the stand-ins for Visual Studio.
/// It only reads the assembly files, and keeps them open until it is disposed.
/// </summary>
public sealed class PlatformCatalog : IDisposable
{
    private readonly Dictionary<string, Lazy<AssemblyIndex?>> _platform;
    private readonly List<Lazy<AssemblyIndex?>> _standIns;

    /// <summary>
    /// Creates a catalogue of these files.
    /// </summary>
    /// <param name="platform">The assemblies of .NET and WpfStudio.</param>
    /// <param name="standIns">The stand-ins, which answer for every assembly of Visual Studio.</param>
    public PlatformCatalog(IEnumerable<string> platform, IEnumerable<string> standIns)
    {
        _platform = platform
            .GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => new Lazy<AssemblyIndex?>(() => AssemblyIndex.Open(group.First())), StringComparer.OrdinalIgnoreCase);
        _standIns = [.. standIns.Select(path => new Lazy<AssemblyIndex?>(() => AssemblyIndex.Open(path)))];
    }

    /// <summary>
    /// A catalogue of everything the running process can load, with the stand-ins given.
    /// </summary>
    public static PlatformCatalog OfThisProcess(IEnumerable<string> standIns)
    {
        var trusted = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "";

        return new PlatformCatalog(trusted.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries), standIns);
    }

    /// <summary>
    /// Whether WpfStudio has an assembly with this name, or a stand-in for it.
    /// </summary>
    public bool HasAssembly(string name) => VisualStudioAssemblies.IsPartOfVisualStudio(name) || _platform.ContainsKey(name);

    /// <summary>
    /// How well something is supported.
    /// </summary>
    public SupportAnswer Check(ApiUse use)
    {
        if (!HasAssembly(use.Assembly))
        {
            return new SupportAnswer(ApiSupport.Missing, $"{use.Assembly} isn't part of .NET 10 or WpfStudio, and the extension doesn't bring it.");
        }

        var type = Find(use.Assembly, use.Type);
        if (type is null)
        {
            return new SupportAnswer(ApiSupport.Missing, "");
        }

        if (use.Kind == ApiUseKind.Type)
        {
            return type.Mark ?? SupportAnswer.Works;
        }

        return FindMember(type, use, []) ?? new SupportAnswer(ApiSupport.Missing, type.HasOverload(use.Member) ? "Only another form of it is there." : "");
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var index in _platform.Values.Concat(_standIns).Where(index => index.IsValueCreated))
        {
            index.Value?.Dispose();
        }
    }

    private SupportAnswer? FindMember(IndexedType type, ApiUse use, HashSet<string> seen)
    {
        if (type.Find(use) is { } answer)
        {
            return answer;
        }

        // .NET doesn't look for a method of an interface in the interfaces that it extends.
        if (type.IsInterface && use.Kind == ApiUseKind.Method)
        {
            return null;
        }

        foreach (var parent in type.Parents)
        {
            if (seen.Add(parent.Type)
                && Find(parent.Assembly, parent.Type) is { } parentType
                && FindMember(parentType, use, seen) is { } inherited)
            {
                return inherited;
            }
        }

        return null;
    }

    // An empty assembly name means "beside the type that names it", which the stand-ins and then everything else answer.
    private IndexedType? Find(string assembly, string type)
    {
        if (assembly.Length == 0 || VisualStudioAssemblies.IsPartOfVisualStudio(assembly))
        {
            var standIn = _standIns.Select(index => index.Value?.Find(type)).FirstOrDefault(found => found is not null) ?? FindForwarded(type);
            if (standIn is not null || assembly.Length > 0)
            {
                return standIn;
            }

            return _platform.Values
                .Where(index => index.IsValueCreated)
                .Select(index => index.Value?.Find(type))
                .FirstOrDefault(found => found is not null);
        }

        var next = assembly;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (next is not null && visited.Add(next) && _platform.TryGetValue(next, out var index) && index.Value is { } opened)
        {
            if (opened.Find(type) is { } found)
            {
                return found;
            }

            next = opened.ForwardOf(type);
        }

        return null;
    }

    // A stand-in can pass a type on to .NET, where that has it by now.
    private IndexedType? FindForwarded(string type)
    {
        var target = _standIns.Select(index => index.Value?.ForwardOf(type)).FirstOrDefault(name => name is not null);

        return target is null || VisualStudioAssemblies.IsPartOfVisualStudio(target) ? null : Find(target, type);
    }
}
