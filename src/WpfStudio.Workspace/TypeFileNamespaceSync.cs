using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects;

namespace WpfStudio.Workspace;

/// <summary>A XAML file the sync may change: its text (an open buffer's when it is open), its version, and its project's assembly.</summary>
public sealed record TypeFileXamlFile(string Path, string Text, long Version, string Assembly);

/// <summary>The edits of one file, against <paramref name="Before"/>.</summary>
public sealed record TypeFileFileEdits(string Path, string Before, IReadOnlyList<TextEdit> Edits);

/// <summary>What "Sync namespaces with folders" would change, and the notes for the review: what was skipped and why.</summary>
public sealed record TypeFileSyncPlan(IReadOnlyList<TypeFileFileEdits> Files, IReadOnlyList<string> Notes, int Moved, int Skipped);

/// <summary>
/// "Sync namespaces with folders": each C# file in scope declares the project's root namespace plus its folder path, and every use of
/// the types that move follows them. In C# that means qualified names (in code, <c>using static</c>, aliases and crefs) rewritten,
/// <c>using</c> directives added where a type is used by its simple name, and removed where this change made them unnecessary or left
/// them naming a namespace that no longer exists; a <c>global using</c> gains the new namespace beside the old one. In XAML the
/// <c>clr-namespace</c> of an <c>xmlns</c> and the <c>x:Class</c> follow. Every simple name in the files touched is looked up again
/// as C# would after the change: a file whose move would leave a name ambiguous, bound to another type, or a XAML prefix split, is
/// left where it is and named in the notes, so nothing is ever half-changed.
/// </summary>
public static class TypeFileNamespaceSync
{
    private const int MaximumRounds = 8;
    private const int CheckedFiles = 150;

    public static async Task<TypeFileSyncPlan> PlanAsync(Solution solution, TypeFileSyncRequest request, IReadOnlyList<TypeFileXamlFile> xaml, CancellationToken cancellationToken = default)
    {
        var notes = new List<string>();
        var skipped = new Dictionary<string, int>(StringComparer.Ordinal);
        void Skip(string reason) => skipped[reason] = skipped.GetValueOrDefault(reason) + 1;
        var candidates = await CandidatesAsync(solution, request, xaml, Skip, cancellationToken).ConfigureAwait(false);
        var excluded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Round? round = null;
        for (var attempt = 0; attempt < MaximumRounds; attempt++)
        {
            var moving = candidates.Where(file => !excluded.ContainsKey(file.Path)).ToArray();
            if (moving.Length == 0)
            {
                round = null;
                break;
            }
            round = await Round.ComputeAsync(solution, moving, xaml, request.UpdateXaml, cancellationToken).ConfigureAwait(false);
            if (round.Problems.Count == 0) break;
            foreach (var (path, reason) in round.Problems) excluded.TryAdd(path, reason);
            round = null;
        }
        if (round is null && candidates.Any(file => !excluded.ContainsKey(file.Path)))
            foreach (var file in candidates) excluded.TryAdd(file.Path, "its uses could not be worked out safely");
        foreach (var (path, reason) in excluded.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            notes.Add($"Left alone: {Path.GetFileName(path)}: {reason}.");
        foreach (var (reason, count) in skipped.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            notes.Add($"Skipped {count} {(count == 1 ? "file" : "files")} {reason}.");
        if (!request.UpdateXaml && round is not null && round.XamlUses > 0)
            notes.Add($"XAML was not updated: {round.XamlUses} {(round.XamlUses == 1 ? "file names" : "files name")} a moved type and will need its xmlns changed by hand.");
        if (round is not null) notes.AddRange(await NewErrorsAsync(solution, round.Files, cancellationToken).ConfigureAwait(false));
        var moved = round?.Moved ?? 0;
        return new(round?.Files ?? [], notes, moved, skipped.Values.Sum() + excluded.Count);
    }

    /// <summary>A file whose one namespace declaration differs from what its folder implies.</summary>
    internal sealed record Candidate(string Path, Document Document, string Old, string New);

    private static async Task<IReadOnlyList<Candidate>> CandidatesAsync(Solution solution, TypeFileSyncRequest request, IReadOnlyList<TypeFileXamlFile> xaml, Action<string> skip, CancellationToken cancellationToken)
    {
        var scopePath = request.Path is null ? null : Path.GetFullPath(request.Path);
        var folder = scopePath is null ? null : Path.GetDirectoryName(scopePath);
        // Without a project named, the current project is the one the current file belongs to.
        var projectPath = request.ProjectPath ?? (scopePath is null ? null
            : solution.GetDocumentIdsWithFilePath(scopePath).Select(id => solution.GetProject(id.ProjectId)?.FilePath).FirstOrDefault(path => path is not null));
        var xamlPaths = xaml.Select(file => Path.GetFullPath(file.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var contexts = solution.Projects.Where(project => project.Language == LanguageNames.CSharp)
            .SelectMany(project => project.Documents.Where(document => document.FilePath is not null))
            .GroupBy(document => Path.GetFullPath(document.FilePath!), StringComparer.OrdinalIgnoreCase);
        var nonProviders = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Candidate>();
        foreach (var group in contexts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = group.Key;
            var inScope = request.Scope switch
            {
                TypeFileScope.CurrentFile => string.Equals(path, scopePath, StringComparison.OrdinalIgnoreCase),
                TypeFileScope.CurrentFolder => folder is not null && IsUnder(path, folder),
                TypeFileScope.CurrentProject => group.Any(document => string.Equals(document.Project.FilePath, projectPath, StringComparison.OrdinalIgnoreCase)),
                _ => true
            };
            if (!inScope) continue;
            // Build output under obj (assembly info, global usings) is no file of the user's, so it is passed over without a note;
            // a generated file kept with the sources is counted, since the user may wonder why it did not move.
            if (GeneratedPaths.IsIntermediate(path)) continue;
            if (IsGenerated(path))
            {
                skip("that are generated");
                continue;
            }
            var documents = group.ToArray();
            if (documents.Any(document => document.Project.FilePath is not { } project || !IsUnder(path, Path.GetDirectoryName(project)!)))
            {
                skip("outside their project's folder (linked files)");
                continue;
            }
            var project = documents[0].Project;
            var projectDirectory = Path.GetDirectoryName(project.FilePath!)!;
            if (!nonProviders.TryGetValue(project.FilePath!, out var excludedFolders)) nonProviders[project.FilePath!] = excludedFolders = NonProviderFolders(project.FilePath!);
            if (excludedFolders.Any(excludedFolder => IsUnder(path, excludedFolder)))
            {
                skip("in folders that do not provide a namespace");
                continue;
            }
            var root = await documents[0].GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            if (root is null) continue;
            var declarations = root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<BaseNamespaceDeclarationSyntax>().ToArray();
            if (declarations.Length == 0)
            {
                if (TypeFileSyntax.TopLevelTypes(root).Count > 0) skip("that declare no namespace");
                continue;
            }
            if (declarations.Length > 1)
            {
                skip("that declare more than one namespace");
                continue;
            }
            var expected = ItemNames.NamespaceForFolder(RootNamespace(project), projectDirectory, Path.GetDirectoryName(path)!);
            if (expected.Length == 0)
            {
                skip("that would need the global namespace");
                continue;
            }
            var declared = NameText(declarations[0].Name);
            if (declared == expected) continue;
            // A code-behind follows its XAML's x:Class, so it moves only when that XAML is there to change with it.
            if (path.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase) && (!request.UpdateXaml || !xamlPaths.Contains(path[..^3])))
            {
                skip(request.UpdateXaml ? "whose XAML could not be read (code-behind)" : "that are code-behind, because XAML is not being updated");
                continue;
            }
            result.Add(new(path, documents[0], declared, expected));
        }
        return result;
    }

    /// <summary>The root namespace of a project: its RootNamespace, else its assembly name, else its name made a namespace.</summary>
    public static string RootNamespace(Project project) =>
        project.DefaultNamespace is { Length: > 0 } declared ? declared
            : project.AssemblyName is { Length: > 0 } assembly ? string.Join('.', assembly.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(ItemNames.SafeIdentifier))
            : ItemNames.DefaultRootNamespace(project.FilePath ?? project.Name);

    /// <summary>
    /// Folders the project file marks as providing no namespace, as Visual Studio's folder property does:
    /// <c>&lt;Folder Include="Shared" NamespaceProvider="false" /&gt;</c> or the same as a child element.
    /// </summary>
    public static IReadOnlyList<string> NonProviderFolders(string projectPath)
    {
        try
        {
            if (!File.Exists(projectPath)) return [];
            var directory = Path.GetDirectoryName(projectPath)!;
            return XDocument.Load(projectPath).Descendants().Where(element => element.Name.LocalName == "Folder")
                .Where(element => string.Equals(((string?)element.Attribute("NamespaceProvider") ?? element.Elements().FirstOrDefault(child => child.Name.LocalName == "NamespaceProvider")?.Value)?.Trim(), "false", StringComparison.OrdinalIgnoreCase))
                .Select(element => (string?)element.Attribute("Include") ?? (string?)element.Attribute("Update"))
                .OfType<string>().Select(include => Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar)))).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return [];
        }
    }

    internal static bool IsUnder(string path, string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsGenerated(string path) => GeneratedPaths.IsIntermediate(path) || path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase);

    internal static string NameText(NameSyntax name) => string.Concat(name.ToString().Where(character => !char.IsWhiteSpace(character)));

    /// <summary>The errors the change brings to the files it touches, which the review shows as notes.</summary>
    private static async Task<IReadOnlyList<string>> NewErrorsAsync(Solution solution, IReadOnlyList<TypeFileFileEdits> files, CancellationToken cancellationToken)
    {
        var changed = solution;
        var ids = new List<DocumentId>();
        foreach (var file in files.Where(file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).Take(CheckedFiles))
            foreach (var id in solution.GetDocumentIdsWithFilePath(file.Path))
            {
                changed = changed.WithDocumentText(id, SourceText.From(WpfStudio.Core.Documents.WorkspaceEditTransaction.ApplyTextEdits(file.Before, file.Edits)));
                ids.Add(id);
            }
        var notes = new List<string>();
        foreach (var id in ids.DistinctBy(id => solution.GetDocument(id)?.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            if (solution.GetDocument(id) is not { } before || changed.GetDocument(id) is not { } after) continue;
            var errorsBefore = await ErrorsAsync(before, cancellationToken).ConfigureAwait(false);
            var errorsAfter = await ErrorsAsync(after, cancellationToken).ConfigureAwait(false);
            var added = errorsAfter.Where(message => !errorsBefore.Contains(message)).ToArray();
            if (added.Length > 0) notes.Add($"Check {Path.GetFileName(before.FilePath)} after applying: {added[0]}");
        }
        return notes;
    }

    private static async Task<HashSet<string>> ErrorsAsync(Document document, CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        return model is null ? [] : model.GetDiagnostics(cancellationToken: cancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Id + " " + diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>One attempt with a set of moving files: the edits, or the files that must stay and why.</summary>
    private sealed class Round
    {
        public List<TypeFileFileEdits> Files { get; } = [];
        public List<(string Path, string Reason)> Problems { get; } = [];
        public int Moved { get; private set; }
        public int XamlUses { get; private set; }

        /// <summary>A type that moves: where it is declared, and its namespace after.</summary>
        private sealed record MovedType(string Assembly, string Old, string Name, int Arity, string New, string File);

        public static async Task<Round> ComputeAsync(Solution solution, IReadOnlyList<Candidate> moving, IReadOnlyList<TypeFileXamlFile> xaml, bool updateXaml, CancellationToken cancellationToken)
        {
            var round = new Round { Moved = moving.Count };
            var movingPaths = moving.ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
            // The types that move, and the parts of partial types that would be left behind.
            var types = new Dictionary<(string Assembly, string Namespace, string Name, int Arity), MovedType>();
            foreach (var file in moving)
            {
                var model = await file.Document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                var root = await file.Document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
                if (model is null || root is null) continue;
                foreach (var declaration in TypeFileSyntax.TopLevelTypes(root))
                {
                    if (model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol symbol) continue;
                    var stays = symbol.DeclaringSyntaxReferences.Select(reference => reference.SyntaxTree).Where(tree => solution.GetDocument(tree) is not null && !IsGenerated(tree.FilePath))
                        .Select(tree => Path.GetFullPath(tree.FilePath)).FirstOrDefault(part => !movingPaths.TryGetValue(part, out var other) || other.New != file.New);
                    if (stays is not null)
                    {
                        round.Problems.Add((file.Path, $"{symbol.Name} is partial and its part in {Path.GetFileName(stays)} does not move with it"));
                        continue;
                    }
                    types[(symbol.ContainingAssembly.Name, file.Old, symbol.Name, symbol.Arity)] = new(symbol.ContainingAssembly.Name, file.Old, symbol.Name, symbol.Arity, file.New, file.Path);
                }
            }
            // Two types of one name arriving in one namespace, or a type arriving where one of its name already is.
            foreach (var clash in types.Values.GroupBy(type => (type.Assembly, type.New, type.Name, type.Arity)).Where(group => group.Count() > 1))
                foreach (var type in clash.Skip(1)) round.Problems.Add((type.File, $"{type.Name} would arrive in {type.New} beside the {type.Name} from {Path.GetFileName(clash.First().File)}"));
            foreach (var type in types.Values)
            {
                if (solution.Projects.FirstOrDefault(project => project.AssemblyName == type.Assembly) is not { } owner
                    || await owner.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not { } compilation) continue;
                INamespaceSymbol? space = compilation.Assembly.GlobalNamespace;
                foreach (var part in type.New.Split('.')) space = space?.GetNamespaceMembers().FirstOrDefault(member => member.Name == part);
                if (space?.GetTypeMembers(type.Name, type.Arity).Any(existing => !types.ContainsKey((type.Assembly, type.New, type.Name, type.Arity))) == true)
                    round.Problems.Add((type.File, $"{type.Name} already exists in {type.New}"));
            }
            if (round.Problems.Count > 0) return round;
            var context = new Context(solution, types.Values.ToDictionary(type => (type.Assembly, type.Old, type.Name, type.Arity), type => type), movingPaths);
            await context.PlanAsync(cancellationToken).ConfigureAwait(false);
            round.Problems.AddRange(context.Problems);
            if (round.Problems.Count > 0) return round;
            // XAML: xmlns and x:Class.
            foreach (var file in xaml)
            {
                var (edits, problems) = TypeFileXamlSync.Rewrite(file.Text, file.Assembly, (assembly, space, name) => context.NewNamespace(assembly, space, name));
                if (!updateXaml)
                {
                    if (edits.Count > 0 || problems.Count > 0) round.XamlUses++;
                    continue;
                }
                foreach (var problem in problems)
                    foreach (var type in problem.Types)
                        if (context.FileOf(problem.Assembly, problem.Namespace, type) is { } declaring)
                            round.Problems.Add((declaring, $"{Path.GetFileName(file.Path)} {problem.Reason}"));
                if (problems.Count == 0 && edits.Count > 0)
                {
                    round.Files.Add(new(file.Path, file.Text, edits));
                    round.XamlUses++;
                }
            }
            if (round.Problems.Count > 0) return round;
            round.Files.InsertRange(0, context.Files);
            return round;
        }

        /// <summary>The C# side of one round: lookups before and after, the edits, and the problems.</summary>
        private sealed class Context(Solution solution, Dictionary<(string Assembly, string Namespace, string Name, int Arity), MovedType> types, Dictionary<string, Candidate> moving)
        {
            public List<TypeFileFileEdits> Files { get; } = [];
            public List<(string Path, string Reason)> Problems { get; } = [];
            private readonly Dictionary<ProjectId, World> _worlds = [];
            /// <summary>Global usings each project gains: the document to add them to, after which line, and the namespaces.</summary>
            private readonly Dictionary<ProjectId, HashSet<string>> _addedGlobals = [];
            private readonly Dictionary<ProjectId, List<(DocumentId Document, UsingDirectiveSyntax After, string Namespace)>> _globalInsertions = [];

            public string? NewNamespace(string assembly, string space, string name) =>
                types.Values.FirstOrDefault(type => type.Assembly == assembly && type.Old == space && type.Name == name)?.New;

            public string? FileOf(string assembly, string space, string name) =>
                types.Values.FirstOrDefault(type => type.Assembly == assembly && type.Old == space && type.Name == name)?.File;

            private World WorldOf(Project project, Compilation compilation) =>
                _worlds.TryGetValue(project.Id, out var world) ? world : _worlds[project.Id] = new World(compilation, types);

            public async Task PlanAsync(CancellationToken cancellationToken)
            {
                var names = types.Values.Select(type => type.Name).Concat(types.Values.Select(type => type.Old.Split('.')[^1])).ToHashSet(StringComparer.Ordinal);
                var assemblies = types.Values.Select(type => type.Assembly).ToHashSet(StringComparer.Ordinal);
                var documents = new List<Document>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var project in solution.Projects.Where(project => project.Language == LanguageNames.CSharp))
                {
                    // Only projects that are, or can see, an assembly with a moving type.
                    if (!assemblies.Contains(project.AssemblyName) && !project.ProjectReferences.Select(reference => solution.GetProject(reference.ProjectId))
                        .Any(referenced => referenced is not null && Sees(referenced, assemblies, []))) continue;
                    foreach (var document in project.Documents)
                    {
                        if (document.FilePath is not { } path || IsGenerated(path) || !seen.Add(Path.GetFullPath(path))) continue;
                        if (moving.ContainsKey(Path.GetFullPath(path)))
                        {
                            documents.Add(document);
                            continue;
                        }
                        var text = (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
                        if (names.Any(name => text.Contains(name, StringComparison.Ordinal))) documents.Add(document);
                    }
                }
                var plans = new List<DocumentPlan>();
                foreach (var document in documents) plans.Add(await DocumentPlan.CreateAsync(this, document, cancellationToken).ConfigureAwait(false));
                // First pass: what each file needs. Global usings gained here change what every file of the project sees.
                foreach (var plan in plans) plan.Resolve(firstPass: true);
                foreach (var plan in plans) plan.Resolve(firstPass: false);
                if (Problems.Count > 0) return;
                foreach (var plan in plans)
                    if (plan.Edits() is { Count: > 0 } edits) Files.Add(new(plan.Path, plan.Text, edits));
                foreach (var (projectId, insertions) in _globalInsertions)
                    foreach (var group in insertions.GroupBy(insertion => insertion.Document))
                    {
                        var existing = Files.FindIndex(file => solution.GetDocument(group.Key)?.FilePath is { } path && string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase));
                        var document = solution.GetDocument(group.Key)!;
                        var text = (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
                        var eol = TypeFileSyntax.LineEnding(text);
                        var added = group.GroupBy(insertion => insertion.After).Select(byLine => new TextEdit(TypeFileSyntax.LineEnd(text, byLine.Key.Span.End), 0,
                            string.Concat(byLine.Select(insertion => insertion.Namespace).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                                .Select(space => TypeFileSyntax.Indentation(text, byLine.Key.SpanStart) + "global using " + space + ";" + eol)))).ToArray();
                        if (existing >= 0) Files[existing] = Files[existing] with { Edits = Merge(Files[existing].Edits, added) };
                        else Files.Add(new(document.FilePath!, text, added));
                    }
            }

            private static bool Sees(Project project, HashSet<string> assemblies, HashSet<ProjectId> visited)
            {
                if (!visited.Add(project.Id)) return false;
                if (assemblies.Contains(project.AssemblyName)) return true;
                return project.ProjectReferences.Any(reference => project.Solution.GetProject(reference.ProjectId) is { } referenced && Sees(referenced, assemblies, visited));
            }

            private static IReadOnlyList<TextEdit> Merge(IReadOnlyList<TextEdit> first, IReadOnlyList<TextEdit> second) =>
                first.Concat(second).OrderBy(edit => edit.Start).ThenByDescending(edit => edit.Length).ToArray();

            public void Problem(string path, string reason)
            {
                if (!Problems.Any(problem => string.Equals(problem.Path, path, StringComparison.OrdinalIgnoreCase))) Problems.Add((path, reason));
            }

            public bool IsMoving(string path, out Candidate candidate) => moving.TryGetValue(Path.GetFullPath(path), out candidate!);

            public MovedType? Moved(INamedTypeSymbol type) =>
                types.GetValueOrDefault((type.ContainingAssembly?.Name ?? "", Namespace(type.ContainingNamespace), type.Name, type.Arity));

            public World World(Project project, Compilation compilation) => WorldOf(project, compilation);

            /// <summary>Asks for a global using of <paramref name="space"/> in the project, beside the global using of <paramref name="old"/>. False when there is none to put it beside.</summary>
            public bool AddGlobal(Project project, string old, string space, IReadOnlyList<(DocumentId Document, UsingDirectiveSyntax Directive)> globals)
            {
                var beside = globals.FirstOrDefault(global => global.Directive.Alias is null && global.Directive.StaticKeyword.IsKind(SyntaxKind.None)
                    && global.Directive.Name is { } name && NameText(name) == old && solution.GetDocument(global.Document)?.FilePath is { } path && !IsGenerated(path));
                if (beside.Directive is null) return false;
                if (!_addedGlobals.TryGetValue(project.Id, out var added)) _addedGlobals[project.Id] = added = new(StringComparer.Ordinal);
                if (added.Add(space))
                {
                    if (!_globalInsertions.TryGetValue(project.Id, out var list)) _globalInsertions[project.Id] = list = [];
                    list.Add((beside.Document, beside.Directive, space));
                }
                return true;
            }

            private readonly Dictionary<ProjectId, IReadOnlyList<(DocumentId, UsingDirectiveSyntax)>> _globalUsings = [];

            /// <summary>The global usings written in a project's files, generated ones included, read once per project.</summary>
            public async Task<IReadOnlyList<(DocumentId, UsingDirectiveSyntax)>> GlobalsAsync(Project project, CancellationToken cancellationToken)
            {
                if (_globalUsings.TryGetValue(project.Id, out var known)) return known;
                var globals = new List<(DocumentId, UsingDirectiveSyntax)>();
                foreach (var other in project.Documents)
                {
                    // Only a file with "global using" in it can declare one; the rest need not be parsed for this.
                    var text = await other.GetTextAsync(cancellationToken).ConfigureAwait(false);
                    if (!text.ToString().Contains("global using", StringComparison.Ordinal)) continue;
                    if (await other.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is CompilationUnitSyntax otherRoot)
                        foreach (var directive in otherRoot.Usings.Where(directive => !directive.GlobalKeyword.IsKind(SyntaxKind.None))) globals.Add((other.Id, directive));
                }
                return _globalUsings[project.Id] = globals;
            }

            public IReadOnlySet<string> AddedGlobals(Project project) => _addedGlobals.TryGetValue(project.Id, out var added) ? added : new HashSet<string>();
        }

        /// <summary>The types and namespaces one compilation sees, before the change and after it.</summary>
        private sealed class World(Compilation compilation, Dictionary<(string Assembly, string Namespace, string Name, int Arity), MovedType> types)
        {
            private readonly Dictionary<string, INamespaceSymbol?> _namespaces = new(StringComparer.Ordinal);
            private readonly Dictionary<string, bool> _existsAfter = new(StringComparer.Ordinal);
            private List<MovedType>? _visible;

            public INamespaceSymbol? FindNamespace(string name)
            {
                if (_namespaces.TryGetValue(name, out var known)) return known;
                INamespaceSymbol? current = compilation.GlobalNamespace;
                if (name.Length > 0)
                    foreach (var part in name.Split('.'))
                        if ((current = current?.GetNamespaceMembers().FirstOrDefault(member => member.Name == part)) is null) break;
                return _namespaces[name] = current;
            }

            /// <summary>The moving types this compilation can see.</summary>
            private List<MovedType> Visible => _visible ??= types.Values.Where(type => Types(type.Old, type.Name, type.Arity, after: false).Any(found => found.Assembly == type.Assembly)).ToList();

            /// <summary>The accessible types of a name in a namespace, as (assembly, namespace) pairs.</summary>
            public IReadOnlyList<(string Assembly, string Namespace)> Types(string space, string name, int arity, bool after)
            {
                var found = new List<(string Assembly, string Namespace)>();
                if (FindNamespace(space) is { } symbol)
                    foreach (var type in symbol.GetTypeMembers(name, arity))
                        if (compilation.IsSymbolAccessibleWithin(type, compilation.Assembly) && !(after && types.ContainsKey((type.ContainingAssembly.Name, space, name, arity))))
                            found.Add((type.ContainingAssembly.Name, space));
                if (after)
                    foreach (var type in Visible.Where(type => type.New == space && type.Name == name && type.Arity == arity))
                        if (!found.Contains((type.Assembly, space))) found.Add((type.Assembly, space));
                return found;
            }

            public bool Exists(string space, bool after)
            {
                if (space.Length == 0) return true;
                if (!after) return FindNamespace(space) is not null;
                if (_existsAfter.TryGetValue(space, out var known)) return known;
                var exists = Visible.Any(type => type.New == space || type.New.StartsWith(space + ".", StringComparison.Ordinal))
                    || FindNamespace(space) is { } symbol && HasStayingType(symbol);
                return _existsAfter[space] = exists;
            }

            private bool HasStayingType(INamespaceSymbol space)
            {
                var name = Namespace(space);
                if (space.GetTypeMembers().Any(type => !types.ContainsKey((type.ContainingAssembly.Name, name, type.Name, type.Arity)))) return true;
                return space.GetNamespaceMembers().Any(HasStayingType);
            }
        }

        private static string Namespace(INamespaceSymbol? space) => space is null || space.IsGlobalNamespace ? "" : space.ToDisplayString();

        /// <summary>One scope C# looks names up in: a namespace and the usings declared for it.</summary>
        private sealed record Level(string Namespace, IReadOnlyList<string> Imports, IReadOnlyList<string> Aliases, bool IsCompilationUnit);

        /// <summary>How a simple name was found: what it names, and the using it came through.</summary>
        private sealed record Lookup(IReadOnlyList<string> Targets, string? Import, bool ViaGlobal)
        {
            public static readonly Lookup None = new([], null, false);
        }

        /// <summary>The names, usings and edits of one C# document.</summary>
        private sealed class DocumentPlan
        {
            private readonly Context _context;
            private readonly Document _document;
            private readonly SemanticModel _model;
            private readonly CompilationUnitSyntax _root;
            private readonly World _world;
            private readonly Candidate? _move;
            private readonly IReadOnlyList<(DocumentId Document, UsingDirectiveSyntax Directive)> _globals;
            private readonly List<(SimpleNameSyntax Name, ISymbol Symbol, bool Extension)> _uses = [];
            private readonly List<TextEdit> _rewrites = [];
            private readonly HashSet<string> _added = new(StringComparer.Ordinal);
            private readonly HashSet<string> _usedBefore = new(StringComparer.Ordinal);
            private readonly HashSet<string> _usedAfter = new(StringComparer.Ordinal);
            public string Path { get; }
            public string Text { get; }

            private DocumentPlan(Context context, Document document, SemanticModel model, CompilationUnitSyntax root, World world, string text,
                IReadOnlyList<(DocumentId, UsingDirectiveSyntax)> globals)
            {
                _context = context;
                _document = document;
                _model = model;
                _root = root;
                _world = world;
                Text = text;
                _globals = globals;
                Path = System.IO.Path.GetFullPath(document.FilePath!);
                _move = context.IsMoving(Path, out var candidate) ? candidate : null;
            }

            public static async Task<DocumentPlan> CreateAsync(Context context, Document document, CancellationToken cancellationToken)
            {
                var project = document.Project;
                // Crefs are only bound when documentation comments are parsed.
                if (project.ParseOptions is CSharpParseOptions { DocumentationMode: DocumentationMode.None } options)
                    document = project.WithParseOptions(options.WithDocumentationMode(DocumentationMode.Parse)).GetDocument(document.Id)!;
                var model = (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
                var root = (CompilationUnitSyntax)(await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
                var text = (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
                var globals = await context.GlobalsAsync(document.Project, cancellationToken).ConfigureAwait(false);
                var plan = new DocumentPlan(context, document, model, root, context.World(document.Project, model.Compilation), text, globals);
                plan.Collect(cancellationToken);
                return plan;
            }

            /// <summary>Finds the names to check, and rewrites the qualified names of moving types.</summary>
            private void Collect(CancellationToken cancellationToken)
            {
                if (_move is not null && _root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault() is { } declaration)
                    _rewrites.Add(new(declaration.Name.SpanStart, declaration.Name.Span.Length, _move.New));
                var rewritten = new List<TextSpan>();
                foreach (var name in _root.DescendantNodes(descendIntoTrivia: true).OfType<SimpleNameSyntax>())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (name.Ancestors().Any(ancestor => ancestor is BaseNamespaceDeclarationSyntax space && space.Name.Span.Contains(name.Span))) continue;
                    if (name is IdentifierNameSyntax { Identifier.ValueText: "var" or "dynamic" or "nameof" or "unmanaged" or "notnull" }) continue;
                    var info = _model.GetSymbolInfo(name, cancellationToken);
                    var symbol = info.Symbol ?? (info.CandidateSymbols.Length == 1 ? info.CandidateSymbols[0] : null);
                    if (symbol is IMethodSymbol { MethodKind: MethodKind.ReducedExtension } extension && extension.ReducedFrom?.ContainingType is { } holder)
                    {
                        _uses.Add((name, holder, true));
                        continue;
                    }
                    if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor) symbol = constructor.ContainingType;
                    if (symbol is INamedTypeSymbol named) symbol = named.OriginalDefinition;
                    var left = Left(name);
                    if (left is not null)
                    {
                        // A qualified name of a moving type: the namespace part names its new namespace.
                        if (symbol is INamedTypeSymbol { ContainingType: null } qualified && _context.Moved(qualified) is { } target
                            && _model.GetSymbolInfo(left, cancellationToken).Symbol is INamespaceSymbol && !rewritten.Any(span => span.OverlapsWith(left.Span)))
                        {
                            var global = left.ToString().StartsWith("global::", StringComparison.Ordinal);
                            _rewrites.Add(new(left.SpanStart, left.Span.Length, (global ? "global::" : "") + target.New));
                            rewritten.Add(left.Span);
                        }
                        continue;
                    }
                    if (_model.GetAliasInfo(name, cancellationToken) is not null) continue;
                    if (name.Ancestors().OfType<UsingDirectiveSyntax>().Any()) continue;
                    if (symbol is INamedTypeSymbol { ContainingType: null } or INamespaceSymbol { IsGlobalNamespace: false }) _uses.Add((name, symbol, false));
                }
                // A leftmost name inside a qualified name that was rewritten is gone.
                _uses.RemoveAll(use => rewritten.Any(span => span.Contains(use.Name.Span)));
            }

            /// <summary>The namespace part on the left of a name, or null when the name is leftmost.</summary>
            private static SyntaxNode? Left(SimpleNameSyntax name) => name.Parent switch
            {
                QualifiedNameSyntax qualified when qualified.Right == name => qualified.Left,
                MemberAccessExpressionSyntax access when access.Name == name => access.Expression,
                AliasQualifiedNameSyntax alias when alias.Name == name => alias.Alias,
                // <see cref="App.Customer"/>: the container of a qualified cref.
                NameMemberCrefSyntax { Parent: QualifiedCrefSyntax qualified } member when qualified.Member == member => qualified.Container,
                _ => null
            };

            /// <summary>Checks every name after the change; adds the usings the first pass finds missing, and reports problems on the second.</summary>
            public void Resolve(bool firstPass)
            {
                _usedBefore.Clear();
                _usedAfter.Clear();
                foreach (var (name, symbol, extension) in _uses)
                {
                    var levels = Levels(name, after: false);
                    var afterLevels = Levels(name, after: true);
                    if (extension)
                    {
                        var holder = (INamedTypeSymbol)symbol;
                        var before = Namespace(holder.ContainingNamespace);
                        var after = _context.Moved(holder)?.New ?? before;
                        Mark(levels, before, _usedBefore);
                        if (!Reaches(afterLevels, after))
                        {
                            if (firstPass) Need(after);
                            else _context.Problem(Owner(holder), $"{System.IO.Path.GetFileName(Path)} could not be given the using its extension methods need");
                        }
                        Mark(afterLevels, after, _usedAfter);
                        continue;
                    }
                    var (text, arity) = NameOf(name, symbol);
                    var found = Find(levels, text, arity, after: false);
                    if (found.Import is { } import && !found.ViaGlobal) _usedBefore.Add(import);
                    var expected = Expected(symbol);
                    var result = Find(afterLevels, text, arity, after: true);
                    if (result.Targets.Count == 1 && result.Targets[0] == expected)
                    {
                        if (result.Import is { } used && !result.ViaGlobal) _usedAfter.Add(used);
                        continue;
                    }
                    if (result.Targets.Count == 0 && symbol is INamedTypeSymbol type && firstPass)
                    {
                        var space = _context.Moved(type)?.New ?? Namespace(type.ContainingNamespace);
                        // A type found through a global using is better served by a global using of its new namespace.
                        if (!(found.ViaGlobal && found.Import is { } old && _context.AddGlobal(_document.Project, old, space, _globals))) Need(space);
                        continue;
                    }
                    var culprit = symbol is INamedTypeSymbol moving && _context.Moved(moving) is { } movedType ? movedType.File : _move?.Path ?? Owner(symbol);
                    _context.Problem(_move?.Path ?? culprit, result.Targets.Count > 1
                        ? $"{text} would be ambiguous in {System.IO.Path.GetFileName(Path)}"
                        : result.Targets.Count == 0 ? $"{text} could not be found from {System.IO.Path.GetFileName(Path)}" : $"{text} would name another type in {System.IO.Path.GetFileName(Path)}");
                }
            }

            private string Owner(ISymbol symbol) => symbol.Locations.FirstOrDefault(location => location.IsInSource)?.SourceTree?.FilePath is { } path && _context.IsMoving(path, out var candidate)
                ? candidate.Path : _move?.Path ?? Path;

            private void Need(string space) => _added.Add(space);

            private static void Mark(IReadOnlyList<Level> levels, string space, HashSet<string> used)
            {
                foreach (var level in levels)
                {
                    if (level.Namespace == space) return;
                    if (level.Imports.Contains(space))
                    {
                        used.Add(space);
                        return;
                    }
                }
            }

            private bool Reaches(IReadOnlyList<Level> levels, string space) =>
                levels.Any(level => level.Namespace == space || level.Imports.Contains(space)) || _context.AddedGlobals(_document.Project).Contains(space);

            private string Expected(ISymbol symbol) => symbol switch
            {
                INamedTypeSymbol type => $"T:{type.ContainingAssembly.Name}|{_context.Moved(type)?.New ?? Namespace(type.ContainingNamespace)}",
                INamespaceSymbol space => "N:" + Namespace(space),
                _ => ""
            };

            /// <summary>The name a lookup uses: an attribute written without its suffix is looked up by its type's name.</summary>
            private static (string Text, int Arity) NameOf(SimpleNameSyntax name, ISymbol symbol)
            {
                var text = name.Identifier.ValueText;
                if (symbol is INamedTypeSymbol type && type.Name != text && type.Name == text + "Attribute") text = type.Name;
                return (text, name is GenericNameSyntax generic ? generic.TypeArgumentList.Arguments.Count : 0);
            }

            /// <summary>
            /// Looks up a simple name as C# does, scope by scope from the innermost namespace outwards: first the namespace's own types
            /// and namespaces, then the aliases and usings declared for it.
            /// </summary>
            private Lookup Find(IReadOnlyList<Level> levels, string name, int arity, bool after)
            {
                foreach (var level in levels)
                {
                    var targets = _world.Types(level.Namespace, name, arity, after).Select(type => $"T:{type.Assembly}|{type.Namespace}").ToList();
                    var nested = level.Namespace.Length == 0 ? name : level.Namespace + "." + name;
                    if (arity == 0 && _world.Exists(nested, after)) targets.Add("N:" + nested);
                    if (targets.Count > 0) return new(targets.Distinct().ToArray(), null, false);
                    if (level.Aliases.Contains(name)) return new(["A:" + name], null, false);
                    var imported = new List<(string Target, string Import, bool Global)>();
                    foreach (var import in level.Imports)
                        foreach (var type in _world.Types(import, name, arity, after))
                            imported.Add(($"T:{type.Assembly}|{type.Namespace}", import, false));
                    if (level.IsCompilationUnit)
                        foreach (var import in GlobalImports(after))
                            foreach (var type in _world.Types(import, name, arity, after))
                                imported.Add(($"T:{type.Assembly}|{type.Namespace}", import, true));
                    var distinct = imported.Select(item => item.Target).Distinct().ToArray();
                    if (distinct.Length > 0) return new(distinct, imported[0].Import, imported.All(item => item.Global));
                }
                return Lookup.None;
            }

            private IEnumerable<string> GlobalImports(bool after)
            {
                var spaces = _globals.Where(global => global.Directive.Alias is null && global.Directive.StaticKeyword.IsKind(SyntaxKind.None) && global.Directive.Name is not null)
                    .Select(global => NameText(global.Directive.Name!));
                return after ? spaces.Concat(_context.AddedGlobals(_document.Project)).Distinct(StringComparer.Ordinal) : spaces.Distinct(StringComparer.Ordinal);
            }

            /// <summary>The scopes around a name, innermost first, before the change or after it (with the new namespace and the usings it adds).</summary>
            private IReadOnlyList<Level> Levels(SyntaxNode node, bool after)
            {
                var levels = new List<Level>();
                var declarations = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().ToArray();
                for (var index = 0; index < declarations.Length; index++)
                {
                    var declaration = declarations[index];
                    var full = FullName(declaration, after);
                    var outer = index + 1 < declarations.Length ? FullName(declarations[index + 1], after) : "";
                    var (imports, aliases) = Imports(declaration.Usings, after && UsingsGoHere(declaration));
                    levels.Add(new(full, imports, aliases, false));
                    for (var parent = Parent(full); parent.Length > 0 && parent != outer; parent = Parent(parent)) levels.Add(new(parent, [], [], false));
                }
                var (rootImports, rootAliases) = Imports(_root.Usings.Where(directive => directive.GlobalKeyword.IsKind(SyntaxKind.None)), after && UsingsGoHere(null));
                levels.Add(new("", rootImports, rootAliases, true));
                return levels;
            }

            private string FullName(BaseNamespaceDeclarationSyntax declaration, bool after)
            {
                if (after && _move is not null) return _move.New;
                return string.Join('.', declaration.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(space => NameText(space.Name)));
            }

            private static string Parent(string space) => space.LastIndexOf('.') is var dot and > 0 ? space[..dot] : "";

            private (IReadOnlyList<string> Imports, IReadOnlyList<string> Aliases) Imports(IEnumerable<UsingDirectiveSyntax> usings, bool withAdded)
            {
                var imports = new List<string>();
                var aliases = new List<string>();
                foreach (var directive in usings)
                {
                    if (directive.Alias is { } alias) aliases.Add(alias.Name.Identifier.ValueText);
                    else if (directive.StaticKeyword.IsKind(SyntaxKind.None) && directive.Name is { } name) imports.Add(NameText(name));
                }
                if (withAdded) imports.AddRange(_added);
                return (imports, aliases);
            }

            /// <summary>Where new usings go: beside the namespace's own usings when it has some, otherwise at the top of the file.</summary>
            private BaseNamespaceDeclarationSyntax? Home() =>
                _root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<BaseNamespaceDeclarationSyntax>().ToArray() is [var only] && only.Usings.Count > 0 ? only : null;

            private bool UsingsGoHere(BaseNamespaceDeclarationSyntax? declaration) => Home() == declaration;

            /// <summary>The edits: the namespace, the qualified names, the usings added and those this change made unnecessary.</summary>
            public IReadOnlyList<TextEdit> Edits()
            {
                var edits = new List<TextEdit>(_rewrites);
                var eol = TypeFileSyntax.LineEnding(Text);
                // Usings that only served the moved types, or that name a namespace this change empties.
                foreach (var directive in TypeFileSyntax.Usings(_root))
                {
                    if (!directive.GlobalKeyword.IsKind(SyntaxKind.None) || directive.Alias is not null || !directive.StaticKeyword.IsKind(SyntaxKind.None) || directive.Name is null) continue;
                    var space = NameText(directive.Name);
                    var emptied = _world.Exists(space, after: false) && !_world.Exists(space, after: true) && !_added.Contains(space);
                    if (emptied || _usedBefore.Contains(space) && !_usedAfter.Contains(space) && !_added.Contains(space)) edits.Add(RemoveLine(directive));
                }
                foreach (var directive in _root.Usings.Where(directive => !directive.GlobalKeyword.IsKind(SyntaxKind.None) && directive.Alias is null && directive.StaticKeyword.IsKind(SyntaxKind.None) && directive.Name is not null))
                {
                    var space = NameText(directive.Name!);
                    if (_world.Exists(space, after: false) && !_world.Exists(space, after: true)) edits.Add(RemoveLine(directive));
                }
                var added = _added.Where(space => !(_move?.New == space) && !ExistingImports().Contains(space)).Order(StringComparer.Ordinal).ToArray();
                if (added.Length > 0) edits.Add(Insert(added, eol));
                return edits.Count == 0 ? [] : edits.OrderBy(edit => edit.Start).ThenByDescending(edit => edit.Length).ToArray();
            }

            private HashSet<string> ExistingImports() => TypeFileSyntax.Usings(_root).Where(directive => directive.Alias is null && directive.StaticKeyword.IsKind(SyntaxKind.None) && directive.Name is not null)
                .Select(directive => NameText(directive.Name!)).ToHashSet(StringComparer.Ordinal);

            private TextEdit RemoveLine(UsingDirectiveSyntax directive)
            {
                var start = TypeFileSyntax.LineStart(Text, directive.SpanStart);
                return TypeFileSyntax.IsBlank(Text, start, directive.SpanStart) ? new(start, TypeFileSyntax.LineEnd(Text, directive.Span.End) - start, "") : new(directive.SpanStart, directive.Span.Length, "");
            }

            /// <summary>New usings, in order among the existing ones when they are sorted, else after them; at the top of the file when there are none.</summary>
            private TextEdit Insert(IReadOnlyList<string> spaces, string eol)
            {
                var home = Home();
                var group = (home?.Usings ?? _root.Usings).Where(directive => directive.GlobalKeyword.IsKind(SyntaxKind.None)).ToArray();
                if (group.Length > 0)
                {
                    var indentation = TypeFileSyntax.Indentation(Text, group[0].SpanStart);
                    var plain = group.Where(directive => directive.Alias is null && directive.StaticKeyword.IsKind(SyntaxKind.None) && directive.Name is not null).ToArray();
                    var sorted = plain.Select(directive => NameText(directive.Name!)).SequenceEqual(plain.Select(directive => NameText(directive.Name!)).Order(UsingOrder.Instance));
                    var before = sorted ? plain.FirstOrDefault(directive => UsingOrder.Instance.Compare(NameText(directive.Name!), spaces[0]) > 0) : null;
                    var lines = string.Concat(spaces.Select(space => indentation + "using " + space + ";" + eol));
                    if (before is not null) return new(TypeFileSyntax.LineStart(Text, before.SpanStart), 0, lines);
                    var last = (plain.Length > 0 ? plain : group)[^1];
                    return new(TypeFileSyntax.LineEnd(Text, last.Span.End), 0, lines);
                }
                // No usings yet: above the first namespace or type, below the header comment and the directives before it,
                // and above the comments of that first declaration.
                var position = Text.Length;
                if (_root.Members.FirstOrDefault() is { } member)
                {
                    var leading = member.GetLeadingTrivia();
                    var floor = TypeFileSyntax.HeaderEnd(_root, Text);
                    foreach (var trivia in leading)
                        if (trivia.IsDirective) floor = Math.Max(floor, TypeFileSyntax.LineEnd(Text, trivia.Span.End));
                    var own = leading.FirstOrDefault(trivia => !trivia.IsDirective && !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia) && trivia.SpanStart >= floor);
                    position = Math.Max(floor, TypeFileSyntax.LineStart(Text, own.RawKind != 0 ? own.SpanStart : member.SpanStart));
                    while (position < member.SpanStart && TypeFileSyntax.IsBlank(Text, position, TypeFileSyntax.LineEnd(Text, position)) && TypeFileSyntax.LineEnd(Text, position) <= member.SpanStart)
                        position = TypeFileSyntax.LineEnd(Text, position);
                }
                return new(position, 0, string.Concat(spaces.Select(space => "using " + space + ";" + eol)) + eol);
            }
        }
    }

    /// <summary>System namespaces first, then the rest, each in ordinal order, as Visual Studio sorts usings.</summary>
    private sealed class UsingOrder : IComparer<string>
    {
        public static readonly UsingOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            static bool IsSystem(string? name) => name is "System" || name?.StartsWith("System.", StringComparison.Ordinal) == true;
            var system = IsSystem(y).CompareTo(IsSystem(x));
            return system != 0 ? system : string.CompareOrdinal(x, y);
        }
    }
}
