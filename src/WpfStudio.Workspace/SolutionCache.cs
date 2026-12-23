using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Host.Mef;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Workspace;

/// <summary>
/// The project model from the last full MSBuild load, saved so the next start can offer language services in
/// seconds instead of waiting for design-time builds. A model that nothing has overtaken is used as it is
/// (<see cref="IsCurrent"/>). Any other is followed by a full load in the background that replaces it, so a model saved before
/// a project file, an MSBuild import beside it or the restore output changed still starts the session: it answers at once
/// and that load corrects it. Only another SDK ignores it, because the references and analyzers it names belong to that
/// SDK's installation.
/// </summary>
internal static class SolutionCache
{
    private const int Format = 1;
    private const int MaximumEntries = 24;
    /// <summary>How long a model is trusted without MSBuild. What the fingerprint cannot see, such as an environment variable a project reads, is caught up with after that.</summary>
    private static readonly TimeSpan TrustedFor = TimeSpan.FromDays(7);
    /// <summary>The build of this library that saved a model. Another one may read projects differently, so it refreshes the model once.</summary>
    private static readonly string Engine = typeof(SolutionCache).Module.ModuleVersionId.ToString("N");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>Overridden by tests; otherwise a per-user folder that survives restarts.</summary>
    internal static string Directory =>
        Environment.GetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE") is { Length: > 0 } custom ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfStudio", "WorkspaceCache");

    internal sealed record Entry(int Format, string Path, string Configuration, string? TargetFramework, string Sdk,
        IReadOnlyList<Stamp> Inputs, IReadOnlyList<CachedProject> Projects, IReadOnlyList<CachedEvaluation> Evaluations,
        IReadOnlyList<WorkspaceProject> Models, string? Fingerprint = null, string? Engine = null, DateTime SavedAt = default, string? LeftOut = null);
    internal sealed record Stamp(string Path, long Ticks, long Length);
    internal sealed record CachedEvaluation(string ProjectPath, ProjectDiscovery.EvaluatedProject Project);
    internal sealed record CachedDocument(string Path, string Name, IReadOnlyList<string> Folders, bool Script);
    internal sealed record CachedReference(string Path, IReadOnlyList<string> Aliases, bool EmbedInteropTypes);
    internal sealed record CachedProjectReference(Guid Project, IReadOnlyList<string> Aliases, bool EmbedInteropTypes);
    internal sealed record CachedProject(Guid Id, string Name, string AssemblyName, string? FilePath, string? OutputFilePath,
        string? OutputRefFilePath, string? CompilationOutputPath, string? DefaultNamespace, CachedCompilation Compilation, CachedParse Parse,
        IReadOnlyList<CachedDocument> Documents, IReadOnlyList<CachedDocument> AdditionalDocuments, IReadOnlyList<CachedDocument> AnalyzerConfigDocuments,
        IReadOnlyList<CachedReference> MetadataReferences, IReadOnlyList<string> Analyzers, IReadOnlyList<CachedProjectReference> ProjectReferences);
    internal sealed record CachedCompilation(OutputKind OutputKind, string? ModuleName, string? MainTypeName, IReadOnlyList<string> Usings,
        OptimizationLevel Optimization, bool CheckOverflow, bool AllowUnsafe, Platform Platform, ReportDiagnostic GeneralDiagnosticOption,
        int WarningLevel, IReadOnlyDictionary<string, ReportDiagnostic> SpecificDiagnosticOptions, NullableContextOptions Nullable,
        bool Deterministic, string? CryptoKeyFile, bool? DelaySign, bool PublicSign, bool ConcurrentBuild);
    internal sealed record CachedParse(LanguageVersion LanguageVersion, DocumentationMode DocumentationMode, IReadOnlyList<string> PreprocessorSymbols,
        IReadOnlyDictionary<string, string> Features);

    internal static string FileFor(LoadWorkspaceRequest request) =>
        Path.Combine(Directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{Path.GetFullPath(request.Path).ToUpperInvariant()}\n{request.Configuration}\n{request.TargetFramework}{ProjectsKey(request.Projects)}")))[..32] + ".json");

    // Each choice of projects is a model of its own: one saved for part of a solution must not start a load of another part, or of
    // all of it. A load of everything keeps the name it always had, so models saved before projects could be chosen still start it.
    private static string ProjectsKey(IReadOnlyList<string>? projects) => projects is not { Count: > 0 } ? ""
        : "\n" + string.Join('\n', projects.Select(project => Path.GetFullPath(project).ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal));

    /// <summary>Returns the model saved for this SDK, otherwise null. <see cref="IsOutOfDate"/> says whether it is behind the disk.</summary>
    public static async Task<Entry?> ReadAsync(LoadWorkspaceRequest request, string sdk, CancellationToken cancellationToken)
    {
        var file = FileFor(request);
        if (!File.Exists(file)) return null;
        Entry? entry;
        try
        {
            await using var stream = SharedFile.OpenRead(file);
            entry = await JsonSerializer.DeserializeAsync<Entry>(stream, Json, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
        if (entry is null || entry.Format != Format || entry.Sdk != sdk || entry.Projects.Count == 0
            || !string.Equals(entry.Path, Path.GetFullPath(request.Path), StringComparison.OrdinalIgnoreCase)) return null;
        return entry;
    }

    /// <summary>A project file, an import beside one or the restore output changed since the model was saved.</summary>
    public static bool IsOutOfDate(Entry entry) => !entry.Inputs.AsParallel().All(Matches);

    /// <summary>
    /// True when a full load would give this model again: everything MSBuild read for it is as it was, no file came or went, and all
    /// that the model names is still there. The start can then do without that load.
    /// </summary>
    public static bool IsCurrent(Entry entry, string? solutionPath, CancellationToken cancellationToken)
    {
        if (entry.Fingerprint is not { } saved || entry.Engine != Engine) return false;
        if (DateTime.UtcNow - entry.SavedAt is var age && (age < TimeSpan.Zero || age > TrustedFor)) return false;
        if (IsOutOfDate(entry) || !AllFiles(entry).AsParallel().WithCancellation(cancellationToken).All(File.Exists)) return false;
        return ProjectFingerprint.Compute(ProjectPaths(entry), DocumentPaths(entry), DirectoryOf(solutionPath), unchangedSince: null, cancellationToken) == saved;
    }

    private static string? DirectoryOf(string? solutionPath) => solutionPath is null ? null : Path.GetDirectoryName(Path.GetFullPath(solutionPath));
    private static string[] ProjectPaths(Entry entry) => entry.Projects.Select(project => project.FilePath).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static IEnumerable<string> DocumentPaths(Entry entry) =>
        entry.Projects.SelectMany(project => project.Documents.Concat(project.AdditionalDocuments).Concat(project.AnalyzerConfigDocuments)).Select(document => document.Path);
    private static HashSet<string> AllFiles(Entry entry) => DocumentPaths(entry).Concat(ProjectPaths(entry))
        .Concat(entry.Projects.SelectMany(project => project.MetadataReferences.Select(reference => reference.Path).Concat(project.Analyzers))).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether anything of this load can be saved. Without a saved model every start waits for MSBuild.</summary>
    public static bool CanSave(Solution solution) => solution.Projects.Any(project => WhyLeftOut(project) is null);

    /// <summary>
    /// The first project a saved model has to do without, with the reason and how many more there are, or null when it has them all.
    /// Such a model never spares a start its MSBuild load, and nothing else tells the user why.
    /// </summary>
    public static string? LeftOut(Solution solution, IReadOnlyDictionary<string, ProjectDiscovery.EvaluatedProject?> evaluations)
    {
        var left = solution.Projects.Select(project => (project.Name, project.FilePath, Reason: WhyLeftOut(project))).Where(project => project.Reason is not null).ToList();
        left.AddRange(evaluations.Where(pair => pair.Value is null && !left.Any(project => string.Equals(project.FilePath, pair.Key, StringComparison.OrdinalIgnoreCase)))
            .Select(pair => (Path.GetFileNameWithoutExtension(pair.Key), (string?)pair.Key, (string?)"MSBuild could not evaluate it")));
        if (left.Count == 0) return null;
        return $"{left[0].Name} ({left[0].Reason})" + (left.Count > 1 ? $" and {left.Count - 1} more" : "");
    }

    /// <summary>Why a project cannot be rebuilt from a saved model, or null when it can.</summary>
    private static string? WhyLeftOut(Project project)
    {
        if (project.Language != LanguageNames.CSharp) return $"a {project.Language} project";
        if (project.FilePath is null) return "it has no project file";
        if (project.CompilationOptions is not CSharpCompilationOptions || project.ParseOptions is not CSharpParseOptions) return "its compiler options are unknown";
        if (project.Documents.Concat<TextDocument>(project.AdditionalDocuments).Concat(project.AnalyzerConfigDocuments).Any(document => document.FilePath is null)) return "it has a file without a path";
        if (project.MetadataReferences.Any(reference => reference is not PortableExecutableReference { FilePath: not null })) return "it has a reference without a file";
        return project.AnalyzerReferences.Any(analyzer => analyzer.FullPath is null) ? "it has an analyzer without a file" : null;
    }

    /// <param name="loadStarted">When the load that made the model began (UTC). A project file written since may have been read before that, so the model is not trusted without a refresh.</param>
    public static void Write(LoadWorkspaceRequest request, string sdk, Solution solution, IReadOnlyDictionary<string, ProjectDiscovery.EvaluatedProject?> evaluations,
        IReadOnlyList<WorkspaceProject> models, string? solutionPath = null, DateTime loadStarted = default)
    {
        // Only C# projects can be rebuilt from saved options. One that cannot be, or that MSBuild failed to evaluate, stays out, and
        // the refresh that follows every start from such a model brings it back: one odd project must not cost the others their start.
        var projects = solution.Projects.Where(project => WhyLeftOut(project) is null).Select(Capture).ToArray();
        if (projects.Length == 0) return;
        var leftOut = LeftOut(solution, evaluations);
        var path = Path.GetFullPath(request.Path);
        // A solution filter is one input and the solution it points at another: either can change which projects there are.
        var inputs = InputsFor(path, projects.Select(project => project.FilePath!), evaluations.Values.OfType<ProjectDiscovery.EvaluatedProject>(), solutionPath);
        var entry = new Entry(Format, path, request.Configuration, request.TargetFramework, sdk, inputs, projects,
            evaluations.Where(pair => pair.Value is not null).Select(pair => new CachedEvaluation(pair.Key, pair.Value!)).ToArray(), models, Engine: Engine, SavedAt: DateTime.UtcNow, LeftOut: leftOut);
        if (leftOut is null && loadStarted != default && inputs.All(input => input.Ticks < loadStarted.Ticks))
            entry = entry with { Fingerprint = ProjectFingerprint.Compute(ProjectPaths(entry), DocumentPaths(entry), DirectoryOf(solutionPath), loadStarted) };
        var file = FileFor(request);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(entry, Json));
            File.Move(temporary, file, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        Prune(file);
    }

    /// <summary>Marks a model as used now, so that a workspace opened often is not forgotten for not having changed.</summary>
    public static void Touch(LoadWorkspaceRequest request)
    {
        try { File.SetLastWriteTimeUtc(FileFor(request), DateTime.UtcNow); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    // Keeps the most recently used workspaces; each entry can be a few megabytes for a large solution. Workspaces that are gone, such
    // as samples in a temporary folder, go first, so that they never push out the ones in use.
    private static void Prune(string keep)
    {
        var folder = new DirectoryInfo(Path.GetDirectoryName(keep)!);
        static void Delete(FileInfo file)
        {
            try { file.Delete(); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
        try
        {
            // Left by a worker that was stopped while it saved.
            foreach (var abandoned in folder.EnumerateFiles("*.tmp").Where(file => file.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1))) Delete(abandoned);
            var entries = folder.EnumerateFiles("*.json").OrderByDescending(file => file.LastWriteTimeUtc).ToList();
            if (entries.Count <= MaximumEntries) return;
            foreach (var gone in entries.Where(file => WorkspaceOf(file.FullName) is { } workspace && !File.Exists(workspace)).ToArray())
            {
                Delete(gone);
                entries.Remove(gone);
            }
            foreach (var stale in entries.Skip(MaximumEntries)) Delete(stale);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The workspace a saved model is for, read from the start of its file; null when it is not there.</summary>
    private static string? WorkspaceOf(string file)
    {
        try
        {
            var start = new byte[4096];
            int length;
            using (var stream = SharedFile.OpenRead(file)) length = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            var reader = new Utf8JsonReader(start.AsSpan(0, length), isFinalBlock: false, state: default);
            while (reader.Read())
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1 && reader.ValueTextEquals(nameof(Entry.Path)))
                    return reader.Read() && reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    public static void Delete(LoadWorkspaceRequest request)
    {
        try { File.Delete(FileFor(request)); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    // The files a design-time build depends on that change without the project file changing: imports found
    // by convention beside the project, the SDK pin, and restore output.
    private static Stamp[] InputsFor(string workspacePath, IEnumerable<string> projectPaths, IEnumerable<ProjectDiscovery.EvaluatedProject> evaluations, string? solutionPath)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { workspacePath };
        if (solutionPath is not null) files.Add(solutionPath);
        foreach (var project in projectPaths)
        {
            files.Add(project);
            files.Add(Path.Combine(Path.GetDirectoryName(project)!, "packages.config")); // Legacy projects restore from it.
            var obj = Path.Combine(Path.GetDirectoryName(project)!, "obj");
            files.Add(Path.Combine(obj, "project.assets.json"));
            files.Add(Path.Combine(obj, Path.GetFileName(project) + ".nuget.g.props"));
            files.Add(Path.Combine(obj, Path.GetFileName(project) + ".nuget.g.targets"));
            for (var directory = Path.GetDirectoryName(project); directory is not null; directory = Path.GetDirectoryName(directory))
                foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", "NuGet.config", "nuget.config" })
                    files.Add(Path.Combine(directory, name));
        }
        foreach (var evaluation in evaluations)
            if (evaluation.ProjectAssetsPath is { Length: > 0 } assets) files.Add(assets);
        return files.Select(StampOf).ToArray();
    }

    private static Stamp StampOf(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(path, file.LastWriteTimeUtc.Ticks, file.Length) : new(path, 0, -1);
    }

    private static bool Matches(Stamp stamp) => StampOf(stamp.Path) == stamp;

    /// <param name="project">One that <see cref="WhyLeftOut"/> has nothing against.</param>
    private static CachedProject Capture(Project project)
    {
        var compilation = (CSharpCompilationOptions)project.CompilationOptions!;
        var parse = (CSharpParseOptions)project.ParseOptions!;
        static CachedDocument Document(TextDocument document) => new(document.FilePath!, document.Name, document.Folders.ToArray(),
            document is Document { SourceCodeKind: SourceCodeKind.Script });
        var references = project.MetadataReferences.Cast<PortableExecutableReference>()
            .Select(reference => new CachedReference(reference.FilePath!, reference.Properties.Aliases.ToArray(), reference.Properties.EmbedInteropTypes)).ToArray();
        var analyzers = project.AnalyzerReferences.Select(analyzer => analyzer.FullPath!).ToArray();
        return new(project.Id.Id, project.Name, project.AssemblyName, project.FilePath, project.OutputFilePath, project.OutputRefFilePath,
            project.CompilationOutputInfo.AssemblyPath, project.DefaultNamespace,
            new(compilation.OutputKind, compilation.ModuleName, compilation.MainTypeName, compilation.Usings.ToArray(), compilation.OptimizationLevel,
                compilation.CheckOverflow, compilation.AllowUnsafe, compilation.Platform, compilation.GeneralDiagnosticOption, compilation.WarningLevel,
                compilation.SpecificDiagnosticOptions, compilation.NullableContextOptions, compilation.Deterministic, compilation.CryptoKeyFile,
                compilation.DelaySign, compilation.PublicSign, compilation.ConcurrentBuild),
            new(parse.SpecifiedLanguageVersion, parse.DocumentationMode, parse.PreprocessorSymbolNames.ToArray(), parse.Features),
            project.Documents.Select(Document).ToArray(), project.AdditionalDocuments.Select(Document).ToArray(),
            project.AnalyzerConfigDocuments.Select(Document).ToArray(), references, analyzers,
            project.ProjectReferences.Select(reference => new CachedProjectReference(reference.ProjectId.Id, reference.Aliases.ToArray(), reference.EmbedInteropTypes)).ToArray());
    }

    /// <summary>Rebuilds the saved solution in a plain workspace. Projects and files deleted since the save are left out.</summary>
    public static (Microsoft.CodeAnalysis.Workspace Workspace, Solution Solution) Create(Entry entry)
    {
        var workspace = new AdhocWorkspace(MSBuildMefHostServices.DefaultServices, "WpfStudio cached workspace");
        // Shared instances let every project reuse one copy of each reference's metadata and symbols.
        var metadata = new Dictionary<(string, string, bool), MetadataReference>();
        var analyzers = new Dictionary<string, AnalyzerReference>(StringComparer.OrdinalIgnoreCase);
        var saved = entry.Projects.Where(project => File.Exists(project.FilePath)).ToArray();
        var ids = saved.ToDictionary(project => project.Id, project => ProjectId.CreateFromSerialized(project.Id, project.Name));
        var projects = new List<ProjectInfo>();
        foreach (var project in saved)
        {
            var id = ids[project.Id];
            var directory = Path.GetDirectoryName(project.FilePath) ?? "";
            IEnumerable<DocumentInfo> Documents(IEnumerable<CachedDocument> documents) => documents.Where(document => File.Exists(document.Path))
                .Select(document => DocumentInfo.Create(DocumentId.CreateNewId(id, document.Name), document.Name, document.Folders,
                    document.Script ? SourceCodeKind.Script : SourceCodeKind.Regular, new FileTextLoader(document.Path, null), document.Path));
            var compilation = project.Compilation;
            var options = new CSharpCompilationOptions(compilation.OutputKind, moduleName: compilation.ModuleName, mainTypeName: compilation.MainTypeName,
                    usings: compilation.Usings, optimizationLevel: compilation.Optimization, checkOverflow: compilation.CheckOverflow,
                    allowUnsafe: compilation.AllowUnsafe, cryptoKeyFile: compilation.CryptoKeyFile, delaySign: compilation.DelaySign,
                    platform: compilation.Platform, generalDiagnosticOption: compilation.GeneralDiagnosticOption, warningLevel: compilation.WarningLevel,
                    specificDiagnosticOptions: compilation.SpecificDiagnosticOptions, concurrentBuild: compilation.ConcurrentBuild,
                    deterministic: compilation.Deterministic, publicSign: compilation.PublicSign, nullableContextOptions: compilation.Nullable)
                .WithXmlReferenceResolver(new XmlFileResolver(directory))
                .WithSourceReferenceResolver(new SourceFileResolver([], directory))
                .WithStrongNameProvider(new DesktopStrongNameProvider())
                .WithAssemblyIdentityComparer(DesktopAssemblyIdentityComparer.Default);
            var parse = new CSharpParseOptions(project.Parse.LanguageVersion, project.Parse.DocumentationMode, SourceCodeKind.Regular, project.Parse.PreprocessorSymbols)
                .WithFeatures(project.Parse.Features);
            var references = project.MetadataReferences.Where(reference => File.Exists(reference.Path)).Select(reference =>
            {
                var key = (reference.Path, string.Join(",", reference.Aliases), reference.EmbedInteropTypes);
                if (metadata.TryGetValue(key, out var existing)) return existing;
                var documentation = Path.ChangeExtension(reference.Path, ".xml");
                return metadata[key] = MetadataReference.CreateFromFile(reference.Path,
                    new MetadataReferenceProperties(MetadataImageKind.Assembly, [.. reference.Aliases], reference.EmbedInteropTypes),
                    File.Exists(documentation) ? XmlDocumentationProvider.CreateFromFile(documentation) : null);
            }).ToArray();
            var analyzerReferences = project.Analyzers.Where(File.Exists)
                .Select(path => analyzers.TryGetValue(path, out var existing) ? existing : analyzers[path] = new AnalyzerFileReference(path, AnalyzerLoader.Instance)).ToArray();
            var info = ProjectInfo.Create(id, VersionStamp.Create(), project.Name, project.AssemblyName, LanguageNames.CSharp, project.FilePath,
                    project.OutputFilePath, options, parse, Documents(project.Documents),
                    project.ProjectReferences.Where(reference => ids.ContainsKey(reference.Project))
                        .Select(reference => new ProjectReference(ids[reference.Project], [.. reference.Aliases], reference.EmbedInteropTypes)),
                    references, analyzerReferences, Documents(project.AdditionalDocuments), outputRefFilePath: project.OutputRefFilePath)
                .WithAnalyzerConfigDocuments(Documents(project.AnalyzerConfigDocuments))
                .WithDefaultNamespace(project.DefaultNamespace)
                .WithCompilationOutputInfo(default(CompilationOutputInfo).WithAssemblyPath(project.CompilationOutputPath));
            projects.Add(info);
        }
        var solution = workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), entry.Path, projects));
        return (workspace, solution);
    }

    /// <summary>
    /// Loads analyzers and source generators for a cached solution: one collectible context per folder,
    /// bounded by an LRU cache so contexts from closed workspaces are unloaded instead of growing unboundedly,
    /// with the compiler and runtime shared from the host and assemblies read from memory so outputs are never locked.
    /// </summary>
    internal sealed class AnalyzerLoader : IAnalyzerAssemblyLoader
    {
        internal const int DefaultMaxContexts = 32;
        public static readonly AnalyzerLoader Instance = new();
        private readonly Lock _gate = new();
        private readonly int _maxContexts;
        private readonly Dictionary<string, LinkedListNode<CacheEntry>> _contexts = new(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<CacheEntry> _lru = new();

        internal AnalyzerLoader(int maxContexts = DefaultMaxContexts)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxContexts, 1);
            _maxContexts = maxContexts;
        }

        internal int ContextCount
        {
            get
            {
                lock (_gate) return _contexts.Count;
            }
        }

        internal bool ContainsDirectory(string directory)
        {
            var normalized = Path.GetFullPath(directory);
            lock (_gate) return _contexts.ContainsKey(normalized);
        }

        internal void Clear()
        {
            List<FolderContext> evicted;
            lock (_gate)
            {
                evicted = new List<FolderContext>(_contexts.Count);
                foreach (var entry in _lru) evicted.Add(entry.Context);
                _contexts.Clear();
                _lru.Clear();
            }
            foreach (var context in evicted) context.Unload();
        }

        public void AddDependencyLocation(string fullPath) { }

        public Assembly LoadFromPath(string fullPath)
        {
            var directory = Path.GetFullPath(Path.GetDirectoryName(fullPath)!);
            FolderContext context;
            List<FolderContext>? evicted = null;
            lock (_gate)
            {
                if (_contexts.TryGetValue(directory, out var existing))
                {
                    if (!ReferenceEquals(existing, _lru.First))
                    {
                        _lru.Remove(existing);
                        _lru.AddFirst(existing);
                    }
                    context = existing.Value.Context;
                }
                else
                {
                    context = new FolderContext(directory);
                    var node = new LinkedListNode<CacheEntry>(new CacheEntry(directory, context));
                    _lru.AddFirst(node);
                    _contexts[directory] = node;
                    while (_contexts.Count > _maxContexts && _lru.Last is { } oldest)
                    {
                        _lru.RemoveLast();
                        _contexts.Remove(oldest.Value.Directory);
                        evicted ??= [];
                        evicted.Add(oldest.Value.Context);
                    }
                }
            }
            if (evicted is not null)
                foreach (var oldContext in evicted) oldContext.Unload();
            return context.LoadFile(fullPath);
        }

        private readonly record struct CacheEntry(string Directory, FolderContext Context);

        private sealed class FolderContext(string directory) : AssemblyLoadContext("WpfStudio analyzers " + directory, isCollectible: true)
        {
            private readonly ConcurrentDictionary<string, Assembly> _loaded = new(StringComparer.OrdinalIgnoreCase);

            public Assembly LoadFile(string path) => _loaded.GetOrAdd(Path.GetFullPath(path), file =>
            {
                using var stream = new MemoryStream(SharedFile.ReadAllBytes(file));
                return LoadFromStream(stream);
            });

            protected override Assembly? Load(AssemblyName name)
            {
                if (name.Name is not { } simple || simple.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal)
                    || simple.StartsWith("System.", StringComparison.Ordinal) || simple is "netstandard" or "mscorlib") return null;
                var candidate = Path.Combine(directory, simple + ".dll");
                return File.Exists(candidate) ? LoadFile(candidate) : null;
            }
        }
    }
}
