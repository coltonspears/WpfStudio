using System.IO;
using System.Reflection;
using WpfStudio.Contracts;
using WpfStudio.PreviewDependencies;

namespace WpfStudio.PreviewHost;

internal sealed partial class PreviewAssemblyResolver
{
    private readonly Dictionary<string, string> _missingDependencies = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<string> _searchDirectories = [];
    private IReadOnlyList<string> _symbolDirectories = [];
    private readonly HashSet<string> _unresolved = new(StringComparer.OrdinalIgnoreCase);
    // File name to the symbol directory it was staged from. Kept for the life of the process: a library loads once, and every later render runs on it.
    private readonly SortedDictionary<string, string> _fromSymbolDirectories = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether anything was looked for in vain since the process started. It stays so: WPF and the runtime remember what they did
    /// not find, and a process given the library later would not look again.
    /// </summary>
    public bool LacksLibraries { get; private set; }

    /// <summary>Takes a failure to load something for a missing library, whoever looked for it.</summary>
    public void NoteFailure(Exception failure)
    {
        for (Exception? exception = failure; exception is not null; exception = exception.InnerException)
            if (exception is FileNotFoundException or FileLoadException or BadImageFormatException or DllNotFoundException or TypeLoadException) LacksLibraries = true;
    }

    private void NoteUnresolved(AssemblyName name)
    {
        // Satellite and serializer probes are optional; anything else is reported if the render fails.
        if (!string.IsNullOrEmpty(name.CultureName) || name.Name!.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)
            || name.Name.EndsWith(".XmlSerializers", StringComparison.OrdinalIgnoreCase)) return;
        LacksLibraries = true;
        lock (_unresolved) _unresolved.Add(name.Name);
    }

    public void ForgetUnresolved() { lock (_unresolved) _unresolved.Clear(); }

    /// <summary>Assemblies requested since the last call that were in neither the output, the staged references, a HintPath folder nor a symbol directory.</summary>
    public IReadOnlyList<string> UnresolvedAssemblies()
    {
        string[] names;
        lock (_unresolved) { names = [.. _unresolved.Order(StringComparer.OrdinalIgnoreCase)]; _unresolved.Clear(); }
        string searched = "the build output" + (_searchDirectories.Count + _symbolDirectories.Count == 0 ? " and restored packages" : ", restored packages")
            + (_searchDirectories.Count == 0 ? "" : $"{(_symbolDirectories.Count == 0 ? " and" : ",")} HintPath folders {string.Join(", ", _searchDirectories)}")
            + (_symbolDirectories.Count == 0 ? "" : $" and symbol directories {string.Join(", ", _symbolDirectories)}");
        return names.Select(name => $"Assembly '{name}' was not found in {searched}. Reference it from the XAML's project, build the project that copies it, " +
            "or add the folder that holds it under Settings > Symbol directories.").ToArray();
    }

    /// <summary>
    /// What this preview runs on that came from a symbol directory. A real run of the project would not find these
    /// libraries there, so every render says which ones they are.
    /// </summary>
    public IReadOnlyList<PreviewDiagnostic> SymbolDirectoryLoads()
    {
        KeyValuePair<string, string>[] staged;
        lock (_fromSymbolDirectories) staged = [.. _fromSymbolDirectories];
        return staged.Concat(NativeLoadsFromSymbolDirectories()).GroupBy(loaded => loaded.Value, StringComparer.OrdinalIgnoreCase).Select(group =>
        {
            var files = group.Select(loaded => loaded.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return new PreviewDiagnostic($"Loaded {string.Join(", ", files)} from symbol directory {group.Key}. " +
                "Neither the build output nor the project's references provide " + (files.Length == 1 ? "it." : "them."), "Information");
        }).ToArray();
    }

    private void StageDependencies(PreviewRequest request)
    {
        _searchDirectories = PreviewDependencyCatalog.SearchDirectories(request);
        _symbolDirectories = PreviewDependencyCatalog.SymbolDirectories(request);
        foreach (var missing in PreviewOutputStage.StageReferences(request, _directory!)) _missingDependencies[missing.Key] = missing.Value;
    }

    /// <summary>A dependency the build recorded that is nowhere it should be, and in no symbol directory either.</summary>
    private FileNotFoundException MissingDependency(string name, string expected) => new(
        $"Preview dependency '{name}' is missing from the built output, its HintPath folder{(_symbolDirectories.Count == 0 ? " and" : ",")} the restored package cache" +
        $"{(_symbolDirectories.Count == 0 ? "" : " and the symbol directories")}. Restore and rebuild the selected project. Expected: {expected}", expected);

    /// <summary>
    /// The copy of a file the search takes: the first folder's that has it, HintPath folders before the symbol
    /// directories from the settings, or those alone with <paramref name="symbolsOnly"/>. Never a filesystem link.
    /// </summary>
    private (string Source, string Directory, bool Symbols)? FindInSearchDirectories(string relative, bool symbolsOnly = false)
    {
        for (int index = symbolsOnly ? _searchDirectories.Count : 0; index < _searchDirectories.Count + _symbolDirectories.Count; index++)
        {
            bool symbols = index >= _searchDirectories.Count;
            string directory = symbols ? _symbolDirectories[index - _searchDirectories.Count] : _searchDirectories[index];
            string source = Path.Combine(directory, relative);
            if (File.Exists(source) && (File.GetAttributes(source) & FileAttributes.ReparsePoint) == 0) return (source, directory, symbols);
        }
        return null;
    }

    /// <summary>
    /// Copies an assembly that is in a HintPath folder but not in the output into the shadow directory, the way
    /// MSBuild would find it beside its references. The symbol directories are searched after those folders.
    /// Returns the staged path, or null when no folder has it.
    /// </summary>
    private string? StageFromSearchDirectories(string fileName, string? culture = null, bool symbolsOnly = false)
    {
        if (_directory is null || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        string relative = string.IsNullOrWhiteSpace(culture) ? fileName : Path.Combine(culture, fileName);
        if (FindInSearchDirectories(relative, symbolsOnly) is not { } found) return null;
        string destination = PreviewDependencyCatalog.Within(_directory, relative.Replace('\\', '/'));
        if (!File.Exists(destination))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(found.Source, destination);
            if (found.Symbols) lock (_fromSymbolDirectories) _fromSymbolDirectories[relative] = found.Directory;
        }
        return destination;
    }

    /// <summary>
    /// Loads the libraries that declare the document's XAML namespaces (XmlnsDefinition), so the XAML reader can map
    /// URL namespaces such as <c>http://schemas.vendor.com/wpf</c> to types. Only assemblies the build placed or
    /// staged at the output root are considered, then HintPath folders and symbol directories, so design-time and
    /// per-platform copies in subfolders are never loaded. Returns diagnostics for namespaces no library declares
    /// and libraries that fail to load, instead of failing the whole preview.
    /// </summary>
    public IReadOnlyList<PreviewDiagnostic> PrepareXamlNamespaces(string text)
    {
        if (_directory is null) return [];
        var use = XamlNamespaceIndex.Read(text);
        if (use.Declared.Count == 0) return [];
        var diagnostics = new List<PreviewDiagnostic>();
        var defined = LoadedXamlNamespaces();
        var output = Directory.EnumerateFiles(_directory, "*.dll").Concat(Directory.EnumerateFiles(_directory, "*.exe"))
            .Order(StringComparer.OrdinalIgnoreCase).Select(ReadLibrary).OfType<XamlNamespaceLibrary>().ToArray();
        var selection = XamlNamespaceIndex.Select(use, output, defined);
        var libraries = selection.Libraries.ToList();
        if (selection.Unresolved.Count > 0 && _searchDirectories.Count + _symbolDirectories.Count > 0)
        {
            // MSBuild normally reports these as references; this covers projects it could not evaluate, and libraries only a symbol directory has.
            var names = output.Select(library => library.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // Of several folders' copies of a file, only the one the search takes is read: it is the one that would be
            // loaded, so it alone can declare a namespace. A file the output already has is the build's and stays.
            var hinted = _searchDirectories.SelectMany(directory => Directory.EnumerateFiles(directory, "*.dll").Take(2_000))
                .Concat(_symbolDirectories.SelectMany(PreviewDependencyCatalog.Libraries))
                .Select(file => Path.GetFileName(file)!).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(file => !File.Exists(Path.Combine(_directory, file)))
                .Select(file => FindInSearchDirectories(file)?.Source).OfType<string>()
                .Select(ReadLibrary).OfType<XamlNamespaceLibrary>().Where(library => !names.Contains(library.Name)).ToArray();
            var fallback = XamlNamespaceIndex.Select(new(selection.Unresolved.ToHashSet(StringComparer.Ordinal), selection.Unresolved.ToHashSet(StringComparer.Ordinal)), hinted, []);
            foreach (var library in fallback.Libraries)
                if (StageFromSearchDirectories(Path.GetFileName(library.Path)) is { } staged)
                {
                    libraries.Add(library with { Path = staged });
                    // One staged from a symbol directory is named on every render, by SymbolDirectoryLoads.
                    if (_searchDirectories.Contains(Path.GetDirectoryName(library.Path)!, StringComparer.OrdinalIgnoreCase))
                        diagnostics.Add(new($"Loaded {library.Name} from HintPath folder {Path.GetDirectoryName(library.Path)} for xmlns \"{string.Join("\", \"", library.Namespaces)}\". MSBuild did not report it as a reference of this project.", "Information"));
                }
            selection = selection with { Unresolved = fallback.Unresolved };
        }
        foreach (var library in libraries)
        {
            try
            {
                if (AppDomain.CurrentDomain.GetAssemblies().Any(assembly => string.Equals(assembly.GetName().Name, library.Name, StringComparison.OrdinalIgnoreCase))) continue;
                // Load by name first so the build's dependency manifest picks the copy a real run would use.
                try { Assembly.Load(AssemblyName.GetAssemblyName(library.Path)); }
                catch (FileNotFoundException) { LoadFromPath(library.Path); }
            }
            catch (Exception exception) when (exception is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                diagnostics.Add(new($"{library.Name} declares xmlns \"{library.Namespaces.FirstOrDefault()}\" but could not be loaded: {exception.Message}", "Warning"));
            }
        }
        if (selection.Unresolved.Count > 0) LacksLibraries = true;
        foreach (var uri in selection.Unresolved)
            diagnostics.Add(new($"No referenced assembly declares xmlns \"{uri}\" with [XmlnsDefinition]. Build the project, and check that the library " +
                "is referenced by the XAML's project or one of its project references, or that its folder is listed under Settings > Symbol directories.", "Warning"));
        return diagnostics;
    }

    private readonly Dictionary<string, (DateTime Written, XamlNamespaceLibrary? Library)> _libraries = new(StringComparer.OrdinalIgnoreCase);
    private XamlNamespaceLibrary? ReadLibrary(string path)
    {
        var written = File.GetLastWriteTimeUtc(path);
        if (_libraries.TryGetValue(path, out var cached) && cached.Written == written) return cached.Library;
        var library = ReadLibraryMetadata(path);
        _libraries[path] = (written, library);
        return library;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Assembly, string[]> LoadedNamespaces = new();
    private static IEnumerable<string> LoadedXamlNamespaces() =>
        AppDomain.CurrentDomain.GetAssemblies().Where(assembly => !assembly.IsDynamic).SelectMany(assembly => LoadedNamespaces.GetValue(assembly, static assembly =>
        {
            try
            {
                return assembly.GetCustomAttributesData()
                    .Where(attribute => attribute.AttributeType.FullName == "System.Windows.Markup.XmlnsDefinitionAttribute" && attribute.ConstructorArguments.Count > 0)
                    .Select(attribute => attribute.ConstructorArguments[0].Value as string).OfType<string>().ToArray();
            }
            catch (Exception exception) when (exception is FileNotFoundException or FileLoadException or TypeLoadException) { return []; }
        }));
}
