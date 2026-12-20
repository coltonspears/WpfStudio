using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace;

/// <summary>One XAML file in one project context, with the uses the XAML language service tied to declarations. Null text: unreadable.</summary>
internal sealed record UnusedCodeXamlFile(ProjectId Project, string Path, string? Text, IReadOnlyList<XamlSymbolOccurrence> Occurrences);

/// <summary>
/// What to search: candidates are declared in <paramref name="Projects"/> (and in <paramref name="FilePath"/> when it is set); uses are
/// looked for in those projects and every project that depends on them. <paramref name="XamlLimits"/> are what the XAML language service
/// could not resolve; they are reported, and a name in the text of any XAML file still makes a declaration only probably unused. A XAML
/// file without text could not be read: then nothing is called certainly unused.
/// </summary>
internal sealed record UnusedCodeInput(Solution Solution, IReadOnlyList<ProjectId> Projects, string? FilePath, UnusedCodeSettings Settings,
    IReadOnlyList<UnusedCodeXamlFile> Xaml, IReadOnlyList<string> XamlLimits, int MaximumFindings = 5000, Func<Project, bool>? IsTestProject = null,
    int Parallelism = 0);

internal sealed record UnusedCodeAnalysis(IReadOnlyList<UnusedCodeFinding> Findings, int Candidates, bool Truncated, IReadOnlyList<string> Limits);

/// <summary>
/// Finds declarations nothing in the solution's C# or XAML uses, without a reference search per declaration. The candidates come
/// from the declarations of the scope; then one pass reads the identifier tokens of every document that could use them, and only a
/// token whose text is a candidate's name is bound by the compiler. A name that appears where no use can be tied to a declaration
/// (a string, a binding path whose source type is unknown, code an #if leaves out) moves the candidate to "probably unused": when
/// unsure, nothing is called unused.
/// </summary>
internal static partial class UnusedCodeFinder
{
    private static readonly SymbolDisplayFormat DisplayFormat = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    // Calls that can create a type nobody names: assembly scanning and Activator.
    private static readonly HashSet<string> ReflectionNames = new(StringComparer.Ordinal) { "GetTypes", "GetExportedTypes", "DefinedTypes", "ExportedTypes", "CreateInstance" };

    public static Task<UnusedCodeAnalysis> FindAsync(UnusedCodeInput input, CancellationToken token) => new UnusedCodeSession(input).FindAsync(null, token);

    /// <summary>
    /// One search over several requests: the candidates and the XAML are read once, each project's documents are scanned once, by
    /// whichever request needs them first, and each request judges only its own projects' declarations. A request sees only what the
    /// projects that could use its declarations contain, so its answer does not depend on which other requests ran first.
    /// </summary>
    internal sealed class UnusedCodeSession(UnusedCodeInput input)
    {
        private readonly State _state = new(input);
        private readonly Lock _gate = new();
        private Task? _prepared;
        private readonly Dictionary<ProjectId, Task> _scans = [];

        /// <summary>Judges the declarations of <paramref name="projects"/>, or of the whole input when null.</summary>
        public async Task<UnusedCodeAnalysis> FindAsync(IReadOnlyCollection<ProjectId>? projects, CancellationToken token)
        {
            // A search stopped while collecting is not resumed: the engine starts a new session for the next run.
            lock (_gate) _prepared ??= _state.PrepareAsync(token);
            await _prepared.WaitAsync(token).ConfigureAwait(false);
            var requested = projects?.ToHashSet();
            var included = _state.Candidates.Where(candidate => requested is null || requested.Contains(candidate.Project.Id)).ToArray();
            if (included.Length == 0) return new([], 0, false, _state.LimitsNow());
            var needed = _state.Needed(included.Select(candidate => candidate.Project.Id).Distinct());
            Task[] scans;
            lock (_gate)
                scans = [.. needed.Select(id => _scans.TryGetValue(id, out var scan) && !scan.IsCanceled && !scan.IsFaulted ? scan : _scans[id] = _state.ScanProjectAsync(id, token))];
            await Task.WhenAll(scans).WaitAsync(token).ConfigureAwait(false);
            var (findings, truncated) = _state.Evaluate(included, needed, token);
            return new(findings, included.Length, truncated, _state.LimitsNow());
        }
    }

    /// <summary>The place of a declaration, the same in every project context of a linked file.</summary>
    internal static string LocationKey(Location location) => location.SourceTree is { } tree
        ? tree.FilePath.ToUpperInvariant() + ":" + location.SourceSpan.Start : "";

    private enum Role { Self, Origin, Generated }

    /// <summary>The source of hints found in XAML, which every request sees: the XAML is read once for the whole solution.</summary>
    private static readonly object FromXaml = new();

    /// <summary>Members that stand or fall together: a dependency property's field, wrapper and accessors.</summary>
    private sealed class Family
    {
        public List<Candidate> Members { get; } = [];
        public bool Kept { get; set; }
    }

    private sealed class Candidate(ISymbol symbol, Project project, bool inTestProject, string kind, string? typeKind)
    {
        public ISymbol Symbol { get; } = symbol;
        public Project Project { get; } = project;
        public bool InTestProject { get; } = inTestProject;
        public string Kind { get; } = kind;
        public string? TypeKind { get; } = typeKind;
        public List<(string Path, TextSpan Span)> Self { get; } = [];
        public string[] Keys { get; set; } = [];
        /// <summary>A Toolkit field or method: generated code that refers to it is not a use, what it generates being used is.</summary>
        public bool Followed { get; set; }
        public bool WriteOnlyEligible { get; set; }
        public Family? Family { get; set; }
        public bool Read, Written, SelfUse, DocUse, TestUse;
        public string? TestWhere;
        private readonly Dictionary<object, (string Hint, string? Where)> _hints = [];

        /// <summary>Whether the position lies in the candidate's own declaration (for a dependency property, any of its family's).</summary>
        public bool Contains(string path, int position) => Self.Any(self => self.Span.Contains(position) && string.Equals(self.Path, path, StringComparison.OrdinalIgnoreCase));

        /// <summary>Records a place where the name appears without a use being proven. <paramref name="source"/> is the project whose
        /// code holds it, or <see cref="FromXaml"/>; of each source's places the first by name is kept, so the result is the same whatever
        /// order the documents are read in.</summary>
        public void Note(string hint, string? where, object source)
        {
            lock (this)
                if (!_hints.TryGetValue(source, out var known) || Before((hint, where), known)) _hints[source] = (hint, where);
        }

        /// <summary>The first hint from the sources a request can see.</summary>
        public (string Hint, string? Where)? HintFrom(IReadOnlySet<ProjectId> visible)
        {
            (string Hint, string? Where)? first = null;
            lock (this)
                foreach (var (source, hint) in _hints)
                    if ((source == FromXaml || source is ProjectId id && visible.Contains(id)) && (first is null || Before(hint, first.Value))) first = hint;
            return first;
        }

        private static bool Before((string Hint, string? Where) one, (string Hint, string? Where) other) =>
            (string.CompareOrdinal(one.Where, other.Where) is var byWhere && byWhere != 0 ? byWhere : string.CompareOrdinal(one.Hint, other.Hint)) < 0;
    }

    private sealed partial class State(UnusedCodeInput input)
    {
        public List<string> Limits { get; } = [];
        public List<Candidate> Candidates { get; } = [];
        private readonly Dictionary<string, List<(Candidate Candidate, Role Role)>> _byKey = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Candidate>> _byName = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<ProjectId, bool> _tests = new();
        private string? _dataGrid;
        private readonly ConcurrentDictionary<ProjectId, string> _reflection = new();
        private readonly ConcurrentDictionary<ProjectId, bool> _incomplete = new();
        private readonly ConcurrentDictionary<ProjectId, ProjectId[]> _users = new();
        private SemaphoreSlim? _throttle;
        private Solution Solution => input.Solution;
        private int Parallelism => input.Parallelism > 0 ? input.Parallelism : Math.Max(1, Environment.ProcessorCount - 1);

        private bool IsTest(Project project) => _tests.GetOrAdd(project.Id, _ => (input.IsTestProject ?? TestMethods.HasFramework)(project));

        private static bool IsApplication(Project project) => project.CompilationOptions?.OutputKind is OutputKind.ConsoleApplication
            or OutputKind.WindowsApplication or OutputKind.WindowsRuntimeApplication;

        // ------------------------------------------------------------------ candidates

        public async Task CollectCandidatesAsync(CancellationToken token)
        {
            string? file = input.FilePath is null ? null : Path.GetFullPath(input.FilePath);
            var documents = input.Projects.Select(Solution.GetProject).OfType<Project>().Where(project => project.Language == LanguageNames.CSharp)
                .SelectMany(project => project.Documents)
                .Where(document => document.FilePath is { } path && (file is null || string.Equals(Path.GetFullPath(path), file, StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            var found = new ConcurrentBag<(int Order, Candidate Candidate)>();
            var kept = new ConcurrentBag<ISymbol>();
            await Parallel.ForEachAsync(documents.Select((document, index) => (document, index)), new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = token },
                async (item, cancel) =>
                {
                    var (document, index) = item;
                    if (await CSharpCodeCleanup.IsGeneratedAsync(document, cancel).ConfigureAwait(false)) return;
                    var root = await document.GetSyntaxRootAsync(cancel).ConfigureAwait(false);
                    var model = await document.GetSemanticModelAsync(cancel).ConfigureAwait(false);
                    if (root is null || model is null) return;
                    bool test = IsTest(document.Project);
                    bool checkPublic = test || IsApplication(document.Project) ? input.Settings.ApplicationPublicMembers : input.Settings.LibraryPublicMembers;
                    int order = 0;
                    foreach (var node in root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax
                                 or EnumDeclarationSyntax or FieldDeclarationSyntax or EventFieldDeclarationSyntax or VariableDeclarationSyntax))
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (node is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or MethodDeclarationSyntax or PropertyDeclarationSyntax
                            or EventDeclarationSyntax or VariableDeclaratorSyntax or EnumMemberDeclarationSyntax)) continue;
                        if (model.GetDeclaredSymbol(node, cancel) is not { } symbol) continue;
                        symbol = symbol.OriginalDefinition;
                        // A field or event declared by a declarator lives in a field declaration.
                        var verdict = UnusedCodeRules.Judge(symbol, checkPublic, input.Settings.EnumMembers);
                        if (verdict == UnusedCodeRules.Verdict.Kept && symbol is not INamedTypeSymbol) kept.Add(symbol);
                        if (verdict != UnusedCodeRules.Verdict.Check) continue;
                        if (CreateCandidate(symbol, document.Project, test) is { } candidate) found.Add((index * 100_000 + order++, candidate));
                    }
                }).ConfigureAwait(false);

            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, candidate) in found.OrderBy(item => item.Order))
            {
                // A linked file declares the same thing in every project it belongs to: the first context stands for all.
                if (!keys.Add(candidate.Keys[0])) continue;
                Candidates.Add(candidate);
                foreach (var key in candidate.Keys) Index(key, candidate, candidate.Followed ? Role.Origin : Role.Self);
                Name(candidate.Symbol.Name, candidate);
                if (candidate.Symbol is INamedTypeSymbol type && type.Name.EndsWith("Attribute", StringComparison.Ordinal) && type.Name.Length > 9)
                    Name(type.Name[..^9], candidate);
            }
            FollowGenerated();
            BuildFamilies(kept);
        }

        private void Index(string key, Candidate candidate, Role role)
        {
            if (!_byKey.TryGetValue(key, out var list)) _byKey[key] = list = [];
            list.Add((candidate, role));
        }

        private void Name(string name, Candidate candidate)
        {
            if (!_byName.TryGetValue(name, out var list)) _byName[name] = list = [];
            if (!list.Contains(candidate)) list.Add(candidate);
        }

        private Candidate? CreateCandidate(ISymbol symbol, Project project, bool test)
        {
            string kind = symbol switch
            {
                INamedTypeSymbol => UnusedCodeKinds.Type,
                IMethodSymbol => UnusedCodeKinds.Method,
                IPropertySymbol => UnusedCodeKinds.Property,
                IEventSymbol => UnusedCodeKinds.Event,
                IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } => UnusedCodeKinds.EnumMember,
                IFieldSymbol => UnusedCodeKinds.Field,
                _ => ""
            };
            if (kind.Length == 0) return null;
            string? typeKind = symbol is INamedTypeSymbol type ? type switch
            {
                { IsRecord: true } => "Record",
                { TypeKind: TypeKind.Interface } => "Interface",
                { TypeKind: TypeKind.Struct } => "Struct",
                { TypeKind: TypeKind.Enum } => "Enum",
                { TypeKind: TypeKind.Delegate } => "Delegate",
                _ => "Class"
            } : null;
            var candidate = new Candidate(symbol, project, test, kind, typeKind)
            {
                Keys = symbol.Locations.Where(location => location.IsInSource).Select(LocationKey).Distinct().ToArray(),
            };
            if (candidate.Keys.Length == 0) return null;
            foreach (var reference in symbol.DeclaringSyntaxReferences)
            {
                var node = reference.GetSyntax();
                // A declarator's own code is its field declaration's attributes, modifiers and type, and the declarator with its initializer:
                // a sibling declarator's initializer that refers to it is a use.
                if (node is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: { } declaration } variables })
                    candidate.Self.Add((reference.SyntaxTree.FilePath, TextSpan.FromBounds(declaration.SpanStart, variables.Variables[0].SpanStart)));
                candidate.Self.Add((reference.SyntaxTree.FilePath, node.Span));
            }
            candidate.Followed = symbol.GetAttributes().Any(UnusedCodeRules.IsToolkitAttribute) && symbol is IFieldSymbol or IMethodSymbol;
            candidate.WriteOnlyEligible = !UnusedCodeRules.IsPublicSurface(symbol) && symbol.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)
                && symbol switch
                {
                    IFieldSymbol { IsConst: false } field => field.ContainingType.TypeKind != TypeKind.Enum && !candidate.Followed,
                    IPropertySymbol { DeclaredAccessibility: Accessibility.Private } property => IsAutoProperty(property),
                    _ => false
                };
            return candidate;
        }

        private static bool IsAutoProperty(IPropertySymbol property) => property.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax())
            .OfType<PropertyDeclarationSyntax>().All(declaration => declaration.ExpressionBody is null && declaration.AccessorList is { } accessors
                && accessors.Accessors.All(accessor => accessor.Body is null && accessor.ExpressionBody is null))
            && !property.IsAbstract && !property.IsPartialDefinition;

        /// <summary>
        /// A Toolkit field or method is used through what is generated from it. Without the generated member (the generator did not
        /// run here) nothing can be said, so the candidate is dropped.
        /// </summary>
        private void FollowGenerated()
        {
            foreach (var candidate in Candidates.Where(candidate => candidate.Followed).ToArray())
            {
                var generated = ToolkitMembers.Related(candidate.Symbol).Skip(1).ToArray();
                if (generated.Length == 0)
                {
                    Drop(candidate);
                    continue;
                }
                foreach (var member in generated)
                {
                    foreach (var location in member.Locations.Where(location => location.IsInSource)) Index(LocationKey(location), candidate, Role.Generated);
                    Name(member.Name, candidate);
                }
            }
        }

        private void Drop(Candidate candidate)
        {
            Candidates.Remove(candidate);
            foreach (var key in candidate.Keys)
                if (_byKey.TryGetValue(key, out var list)) list.RemoveAll(item => item.Candidate == candidate);
            if (_byName.TryGetValue(candidate.Symbol.Name, out var named)) named.Remove(candidate);
        }

        /// <summary>
        /// A dependency property (or routed event) is a static field, a CLR wrapper and static accessors that only make sense together:
        /// any of them used from outside the group keeps all of them, and any kept by a rule keeps the rest.
        /// </summary>
        private void BuildFamilies(IEnumerable<ISymbol> kept)
        {
            var keptKeys = kept.SelectMany(symbol => symbol.Locations).Where(location => location.IsInSource).Select(LocationKey).ToHashSet(StringComparer.Ordinal);
            foreach (var field in Candidates.Where(candidate => candidate.Symbol is IFieldSymbol { IsStatic: true }).ToArray())
            {
                var symbol = (IFieldSymbol)field.Symbol;
                string typeName = symbol.Type.Name;
                string? name = typeName switch
                {
                    "DependencyProperty" or "DependencyPropertyKey" when symbol.Name.EndsWith("Property", StringComparison.Ordinal) => symbol.Name[..^"Property".Length],
                    "DependencyPropertyKey" when symbol.Name.EndsWith("PropertyKey", StringComparison.Ordinal) => symbol.Name[..^"PropertyKey".Length],
                    "RoutedEvent" when symbol.Name.EndsWith("Event", StringComparison.Ordinal) => symbol.Name[..^"Event".Length],
                    _ => null
                };
                if (string.IsNullOrEmpty(name) || field.Family is not null) continue;
                var family = new Family();
                var type = symbol.ContainingType;
                foreach (var memberName in new[] { name, name + "Property", name + "PropertyKey", name + "Event", "Get" + name, "Set" + name, "Add" + name + "Handler", "Remove" + name + "Handler" })
                foreach (var member in type.GetMembers(memberName))
                {
                    var keys = member.Locations.Where(location => location.IsInSource).Select(LocationKey).ToArray();
                    if (keys.Any(keptKeys.Contains)) family.Kept = true;
                    var candidate = Candidates.FirstOrDefault(item => item.Keys.Intersect(keys).Any());
                    if (candidate is null || candidate.Family is not null) continue;
                    candidate.Family = family;
                    family.Members.Add(candidate);
                }
                var spans = family.Members.SelectMany(member => member.Self).ToArray();
                foreach (var member in family.Members)
                {
                    member.Self.Clear();
                    member.Self.AddRange(spans);
                    Name(name, member);
                }
            }
        }

        // ------------------------------------------------------------------ C#

        /// <summary>What every request of a search shares: the candidates, and the uses and hints in the XAML.</summary>
        public async Task PrepareAsync(CancellationToken token)
        {
            await Task.Yield();
            await CollectCandidatesAsync(token).ConfigureAwait(false);
            if (Candidates.Count > 0) await ScanXamlAsync(token).ConfigureAwait(false);
        }

        public string[] LimitsNow()
        {
            lock (Limits) return [.. Limits.Distinct()];
        }

        /// <summary>A project and every project that depends on it: the ones whose code could use its declarations.</summary>
        private ProjectId[] Users(ProjectId project) => _users.GetOrAdd(project, id => [id, .. Solution.GetProjectDependencyGraph().GetProjectsThatTransitivelyDependOnThisProject(id)]);

        /// <summary>The projects to scan for uses of declarations in <paramref name="owners"/>: their users, and the users of every project
        /// that shares one of their files, since a linked file's declarations are listed once for all its projects.</summary>
        public HashSet<ProjectId> Needed(IEnumerable<ProjectId> owners)
        {
            var needed = new HashSet<ProjectId>();
            foreach (var owner in owners)
            {
                needed.UnionWith(Users(owner));
                foreach (var path in Solution.GetProject(owner)?.Documents.Select(document => document.FilePath).OfType<string>() ?? [])
                    foreach (var linked in Solution.GetDocumentIdsWithFilePath(path).Select(id => id.ProjectId).Where(id => id != owner).Distinct())
                        needed.UnionWith(Users(linked));
            }
            return needed;
        }

        /// <summary>Reads every document of one project, its generated ones included, for uses and hints.</summary>
        public async Task ScanProjectAsync(ProjectId id, CancellationToken token)
        {
            await Task.Yield();
            if (Solution.GetProject(id) is not { Language: LanguageNames.CSharp } project) return;
            var documents = project.Documents.Select(document => (Document: document, Generated: false)).ToList();
            try
            {
                documents.AddRange((await project.GetSourceGeneratedDocumentsAsync(token).ConfigureAwait(false)).Select(document => ((Document)document, true)));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                lock (Limits)
                {
                    Limits.Add($"The source generators of {Trimmed(project.Name)} failed, so what they generate was not searched");
                    _incomplete[id] = true;
                }
            }
            var lookup = _byName.GetAlternateLookup<ReadOnlySpan<char>>();
            // Requests scan projects side by side; one throttle keeps the documents read at once to the parallelism asked for.
            lock (Limits) _throttle ??= new SemaphoreSlim(Parallelism);
            await Parallel.ForEachAsync(documents, new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = token },
                async (item, cancel) =>
                {
                    await _throttle.WaitAsync(cancel).ConfigureAwait(false);
                    try
                    {
                        await ScanDocumentAsync(item.Document, item.Generated || await CSharpCodeCleanup.IsGeneratedAsync(item.Document, cancel).ConfigureAwait(false), lookup, cancel).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        lock (Limits)
                        {
                            Limits.Add($"{item.Document.Name} could not be read");
                            _incomplete[id] = true;
                        }
                    }
                    finally
                    {
                        _throttle.Release();
                    }
                }).ConfigureAwait(false);
            // A project missing a reference or a generated part binds what uses it to nothing: its uses cannot be trusted to be seen.
            if (await project.GetCompilationAsync(token).ConfigureAwait(false) is { } compilation
                && compilation.GetDeclarationDiagnostics(token).FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && MissingIds.Contains(diagnostic.Id)) is { } missing)
            {
                _broken[id] = $"{Trimmed(project.Name)} does not compile completely ({missing.Id}: {missing.GetMessage(System.Globalization.CultureInfo.InvariantCulture)})";
                lock (Limits) Limits.Add(_broken[id]);
            }
        }

        /// <summary>Errors that mean a type, a namespace, a reference or a partial method's other part is missing.</summary>
        private static readonly HashSet<string> MissingIds = ["CS0246", "CS0234", "CS0012", "CS0518", "CS0400", "CS0759", "CS8795"];
        private readonly ConcurrentDictionary<ProjectId, string> _broken = new();

        private static string Trimmed(string projectName) => projectName.LastIndexOf('(') is > 0 and var framework && projectName.EndsWith(')') ? projectName[..framework] : projectName;

        /// <summary>The first of the projects that could use the candidate that does not compile completely.</summary>
        private string? BrokenFor(Candidate candidate) => _broken.IsEmpty ? null
            : Users(candidate.Project.Id).Select(id => _broken.GetValueOrDefault(id)).OfType<string>().Order(StringComparer.Ordinal).FirstOrDefault();

        private async Task ScanDocumentAsync(Document document, bool generated, Dictionary<string, List<Candidate>>.AlternateLookup<ReadOnlySpan<char>> lookup, CancellationToken cancellationToken)
        {
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            if (root is null) return;
            var tree = root.SyntaxTree;
            string path = document.FilePath ?? tree.FilePath;
            SemanticModel? model = null;
            bool test = IsTest(document.Project);
            int counted = 0;
            foreach (var token in root.DescendantTokens(descendIntoTrivia: true))
            {
                if ((++counted & 0x3FF) == 0) cancellationToken.ThrowIfCancellationRequested();
                if (token.ContainsDirectives && !generated)
                    foreach (var trivia in token.LeadingTrivia)
                        if (trivia.IsKind(SyntaxKind.DisabledTextTrivia)) Words(trivia.ToString(), trivia.SpanStart, lookup, (candidate, start) =>
                        {
                            if (!candidate.Contains(path, start)) candidate.Note("Its name appears in code that an #if leaves out", Where(tree, start), document.Project.Id);
                        });
                switch (token.Kind())
                {
                    case SyntaxKind.IdentifierToken:
                        if (!generated && ReflectionNames.Contains(token.ValueText))
                            _reflection.AddOrUpdate(document.Project.Id, Where(tree, token.SpanStart), (_, known) => Min(known, Where(tree, token.SpanStart)));
                        if (!lookup.TryGetValue(token.ValueText.AsSpan(), out var named)) continue;
                        model ??= await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                        if (model is null) return;
                        Reference(token, named, model, path, test, generated, document.Project.Id, cancellationToken);
                        break;
                    case SyntaxKind.StringLiteralToken or SyntaxKind.InterpolatedStringTextToken or SyntaxKind.SingleLineRawStringLiteralToken
                        or SyntaxKind.MultiLineRawStringLiteralToken or SyntaxKind.Utf8StringLiteralToken or SyntaxKind.Utf8SingleLineRawStringLiteralToken
                        or SyntaxKind.Utf8MultiLineRawStringLiteralToken or SyntaxKind.CharacterLiteralToken:
                        if (generated) continue;
                        // A declaration's own text naming it, as a dependency property's registration does, is not a use.
                        Words(token.Text, token.SpanStart, lookup, (candidate, start) =>
                        {
                            if (!candidate.Contains(path, start)) candidate.Note("Its name appears in a string, which reflection or a binding could use", Where(tree, start), document.Project.Id);
                        });
                        break;
                }
            }
        }

        private static string Min(string one, string other) => string.CompareOrdinal(one, other) <= 0 ? one : other;

        private void Reference(SyntaxToken token, List<Candidate> named, SemanticModel model, string path, bool test, bool generated, ProjectId source, CancellationToken cancel)
        {
            var node = token.Parent;
            if (node is null) return;
            bool inTrivia = node.AncestorsAndSelf(ascendOutOfTrivia: false).Any(ancestor => ancestor is StructuredTriviaSyntax);
            if (inTrivia)
            {
                // A cref names a declaration without using it; any other structured trivia (#if, #region) names no declaration.
                if (node.FirstAncestorOrSelf<CrefSyntax>(ascendOutOfTrivia: false) is not { } cref) return;
                var info = model.GetSymbolInfo(node is IdentifierNameSyntax or GenericNameSyntax ? node : cref, cancel);
                foreach (var symbol in Symbols(info)) Mark(symbol, path, token.SpanStart, UseKind.Documentation, test, generated);
                return;
            }
            if (node is not (IdentifierNameSyntax or GenericNameSyntax))
            {
                // A declaration. One that overrides is a use of what it overrides: removing the base would break it.
                if (model.GetDeclaredSymbol(node, cancel) is { IsOverride: true } overriding)
                    for (var overridden = Overridden(overriding); overridden is not null; overridden = Overridden(overridden))
                        Mark(overridden, path, token.SpanStart, UseKind.Read, test, generated);
                return;
            }
            var symbols = Symbols(model.GetSymbolInfo(node, cancel)).ToArray();
            if (symbols.Length == 0)
            {
                // An anonymous type's member or a named argument declares a name rather than using one.
                if (node.Parent is NameEqualsSyntax or NameColonSyntax) return;
                if (!generated)
                {
                    string where = Where(model.SyntaxTree, token.SpanStart);
                    foreach (var candidate in named) candidate.Note("Its name is used where the compiler could not tell what it refers to", where, source);
                    return;
                }
            }
            var use = IsWrite(node) ? UseKind.Write : UseKind.Read;
            foreach (var symbol in symbols) Mark(symbol, path, token.SpanStart, use, test, generated);
        }

        private static ISymbol? Overridden(ISymbol symbol) => symbol switch
        {
            IMethodSymbol method => method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            IEventSymbol @event => @event.OverriddenEvent,
            _ => null
        };

        private static IEnumerable<ISymbol> Symbols(SymbolInfo info)
        {
            var all = info.Symbol is { } symbol ? [symbol] : info.CandidateSymbols.AsEnumerable();
            foreach (var each in all)
            {
                var current = each is IAliasSymbol alias ? alias.Target : each;
                if (current is IMethodSymbol { ReducedFrom: { } reduced }) current = reduced;
                current = current.OriginalDefinition;
                yield return current;
                // An attribute or object creation can bind to the constructor: that is a use of its type.
                if (current is IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { } type }) yield return type.OriginalDefinition;
            }
        }

        /// <summary>The left side of a plain assignment, in code or an object initializer: the value is replaced, not read.</summary>
        private static bool IsWrite(SyntaxNode node)
        {
            var expression = node.Parent is MemberAccessExpressionSyntax access && access.Name == node ? access
                : node.Parent is MemberBindingExpressionSyntax binding && binding.Name == node ? (SyntaxNode)binding : node;
            if (expression.Parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == expression) expression = conditional;
            return expression.Parent is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment && assignment.Left == expression;
        }

        private enum UseKind { Read, Write, Documentation, Xaml }

        private void Mark(ISymbol symbol, string path, int position, UseKind use, bool test, bool generated)
        {
            foreach (var location in symbol.Locations)
            {
                if (!location.IsInSource || !_byKey.TryGetValue(LocationKey(location), out var targets)) continue;
                foreach (var (candidate, role) in targets)
                {
                    if (role == Role.Origin && generated) continue;
                    Apply(candidate, path, position, use, test);
                }
            }
            // A member used from outside its type uses the type, which matters for a type only its members name: an extension class.
            if (use == UseKind.Documentation) return;
            for (var type = symbol.ContainingType; type is not null; type = type.ContainingType)
                foreach (var location in type.Locations)
                    if (location.IsInSource && _byKey.TryGetValue(LocationKey(location), out var targets))
                        foreach (var (candidate, _) in targets) Apply(candidate, path, position, UseKind.Read, test);
        }

        private static void Apply(Candidate candidate, string path, int position, UseKind use, bool test)
        {
            lock (candidate)
            {
                if (use != UseKind.Xaml && candidate.Contains(path, position))
                {
                    candidate.SelfUse = true;
                    return;
                }
                switch (use)
                {
                    case UseKind.Documentation:
                        candidate.DocUse = true;
                        break;
                    case UseKind.Xaml:
                        candidate.Read = true;
                        break;
                    case UseKind.Write when !(test && !candidate.InTestProject):
                        candidate.Written = true;
                        break;
                    default:
                        if (test && !candidate.InTestProject)
                        {
                            candidate.TestUse = true;
                            candidate.TestWhere ??= Path.GetFileName(path);
                        }
                        else candidate.Read = true;
                        break;
                }
            }
        }

        /// <summary>Calls <paramref name="found"/> for each identifier-like word of <paramref name="text"/> that names a candidate.</summary>
        private static void Words(string text, int offset, Dictionary<string, List<Candidate>>.AlternateLookup<ReadOnlySpan<char>> lookup, Action<Candidate, int> found)
        {
            var span = text.AsSpan();
            for (int i = 0; i < span.Length;)
            {
                if (!(char.IsLetter(span[i]) || span[i] == '_'))
                {
                    i++;
                    continue;
                }
                int start = i;
                while (i < span.Length && (char.IsLetterOrDigit(span[i]) || span[i] == '_')) i++;
                if (lookup.TryGetValue(span[start..i], out var named))
                    foreach (var candidate in named) found(candidate, offset + start);
            }
        }

        private static string Where(SyntaxTree tree, int position) => $"{Path.GetFileName(tree.FilePath)} line {tree.GetLineSpan(new TextSpan(position, 0)).StartLinePosition.Line + 1}";

        // ------------------------------------------------------------------ XAML

        public async Task ScanXamlAsync(CancellationToken token)
        {
            lock (Limits)
            {
                Limits.AddRange(input.XamlLimits);
                if (input.Xaml.Any(file => file.Text is null)) Limits.Add("Some XAML files could not be read");
            }
            var compilations = new Dictionary<ProjectId, Compilation?>();
            var lookup = _byName.GetAlternateLookup<ReadOnlySpan<char>>();
            var worded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in input.Xaml)
            {
                token.ThrowIfCancellationRequested();
                foreach (var occurrence in file.Occurrences) Mark(occurrence.Symbol, file.Path, occurrence.Start, UseKind.Xaml, false, false);
                if (file.Text is not { } text) continue;
                if (!compilations.TryGetValue(file.Project, out var compilation))
                    compilations[file.Project] = compilation = Solution.GetProject(file.Project) is { } project ? await project.GetCompilationAsync(token).ConfigureAwait(false) : null;
                if (compilation is not null) ResolveXaml(file, text, compilation, token);
                // Linked contexts of one file share its words.
                if (!worded.Add(file.Path)) continue;
                SourceText? lines = null;
                Words(text, 0, lookup, (candidate, start) =>
                {
                    lines ??= SourceText.From(text);
                    candidate.Note("Its name appears in XAML where it could not be tied to this declaration", $"{Path.GetFileName(file.Path)} line {lines.Lines.GetLineFromPosition(start).LineNumber + 1}", FromXaml);
                });
            }
        }

        // ------------------------------------------------------------------ verdicts

        /// <summary>Judges <paramref name="included"/> by the uses and hints found in <paramref name="visible"/> projects and the XAML.</summary>
        public (IReadOnlyList<UnusedCodeFinding> Findings, bool Truncated) Evaluate(IReadOnlyList<Candidate> included, IReadOnlySet<ProjectId> visible, CancellationToken token)
        {
            // Every readable XAML file's words were searched, so a use the XAML language service could not resolve still left a hint;
            // only a file that could not be read at all leaves the XAML unknown.
            var xamlIncomplete = input.Xaml.Any(file => file.Text is null);
            var hints = new Dictionary<Candidate, (string Hint, string? Where)>();
            foreach (var candidate in included)
                if (candidate.HintFrom(visible) is { } hint) hints[candidate] = hint;
            // A member whose name may be used somewhere hidden makes its type probably used too.
            foreach (var (member, (hint, where)) in hints.Where(pair => pair.Key.Symbol is not INamedTypeSymbol).OrderBy(pair => pair.Value.Where, StringComparer.Ordinal).ToArray())
                for (var type = member.Symbol.ContainingType; type is not null; type = type.ContainingType)
                    foreach (var location in type.Locations)
                        if (location.IsInSource && _byKey.TryGetValue(LocationKey(location), out var targets))
                            foreach (var (owner, _) in targets) hints.TryAdd(owner, (hint + $" (its member {member.Symbol.Name})", where));
            string? reflection = visible.Select(id => _reflection.GetValueOrDefault(id)).OfType<string>().Order(StringComparer.Ordinal).FirstOrDefault();
            var reported = new Dictionary<Candidate, (string Group, string Reason, string? Where, bool CanRemove)>();
            foreach (var candidate in included)
            {
                token.ThrowIfCancellationRequested();
                if (Verdict(candidate, xamlIncomplete, hints, reflection) is { } verdict) reported[candidate] = verdict;
            }
            // Members of a type that is itself listed go with it: listing them too says the same thing many times.
            var listedTypes = reported.Keys.Where(candidate => candidate.Symbol is INamedTypeSymbol).SelectMany(candidate => candidate.Keys).ToHashSet(StringComparer.Ordinal);
            bool InListedType(Candidate candidate)
            {
                for (var type = candidate.Symbol.ContainingType; type is not null; type = type.ContainingType)
                    if (type.Locations.Any(location => location.IsInSource && listedTypes.Contains(LocationKey(location)))) return true;
                return false;
            }
            var groups = UnusedCodeGroups.All.ToList();
            var findings = reported.Where(pair => !InListedType(pair.Key)).Select(pair => Finding(pair.Key, pair.Value))
                .OrderBy(finding => groups.IndexOf(finding.Group)).ThenBy(finding => finding.ProjectName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(finding => finding.Path, StringComparer.OrdinalIgnoreCase).ThenBy(finding => finding.Start).ToList();
            bool truncated = findings.Count > input.MaximumFindings;
            return (truncated ? findings.Take(input.MaximumFindings).ToArray() : findings, truncated);
        }

        private (string Group, string Reason, string? Where, bool CanRemove)? Verdict(Candidate candidate, bool xamlIncomplete,
            Dictionary<Candidate, (string Hint, string? Where)> hints, string? reflection)
        {
            var members = candidate.Family?.Members ?? [candidate];
            if (candidate.Family is { Kept: true }) return null;
            bool read = members.Any(member => member.Read), written = members.Any(member => member.Written), test = members.Any(member => member.TestUse);
            if (read) return null;
            var hinted = members.Where(hints.ContainsKey).Select(member => hints[member]).OrderBy(found => found.Where, StringComparer.Ordinal).FirstOrDefault();
            string? hint = hinted.Hint, where = hinted.Where;
            if (hint is null && reflection is not null && candidate.Symbol is INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false } created
                && (created.BaseType?.SpecialType != SpecialType.System_Object || !created.Interfaces.IsEmpty))
            {
                hint = "The solution creates types by reflection, which could create this one";
                where = reflection;
            }
            if (hint is null && _dataGrid is not null && candidate.Symbol is IPropertySymbol { IsStatic: false, DeclaredAccessibility: Accessibility.Public })
            {
                hint = "A DataGrid that makes its own columns shows every public property";
                where = _dataGrid;
            }
            if (hint is not null) return (UnusedCodeGroups.Probably, hint + (test ? ". Tests refer to it too" : ""), where, !test && !written);
            if (BrokenFor(candidate) is { } broken) return (UnusedCodeGroups.Probably, broken + ", so a use there may not have been recognized", null, !test && !written);
            if (test)
                return input.Settings.TestOnly ? (UnusedCodeGroups.TestsOnly, "Only tests refer to it", members.Select(member => member.TestWhere).FirstOrDefault(found => found is not null), false) : null;
            if (written)
            {
                if (!candidate.WriteOnlyEligible) return null;
                return candidate.Symbol is IFieldSymbol { Type: { IsReferenceType: true, SpecialType: not SpecialType.System_String } }
                    ? (UnusedCodeGroups.Probably, "Only written, never read; the object it holds may be kept alive on purpose", null, false)
                    : (UnusedCodeGroups.Unused, "Only written, never read", null, false);
            }
            if (xamlIncomplete || Users(candidate.Project.Id).Any(_incomplete.ContainsKey))
                return (UnusedCodeGroups.Probably, "Some of the solution could not be read, so a use there may have been missed", null, true);
            string reason = members.Any(member => member.SelfUse) ? "Only its own members refer to it"
                : members.Any(member => member.DocUse) ? "Only documentation refers to it" : "Nothing refers to it";
            return (UnusedCodeGroups.Unused, reason, null, true);
        }

        private static UnusedCodeFinding Finding(Candidate candidate, (string Group, string Reason, string? Where, bool CanRemove) verdict)
        {
            var symbol = candidate.Symbol;
            var location = symbol.Locations.Where(location => location.IsInSource && !ToolkitMembers.IsGeneratedPath(location.SourceTree!.FilePath))
                .OrderBy(location => location.SourceTree!.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(location => location.SourceSpan.Start).First();
            var line = location.GetLineSpan().StartLinePosition;
            string container = symbol.ContainingType?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                ?? (symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : "");
            string display = symbol is IMethodSymbol or INamedTypeSymbol ? symbol.ToDisplayString(DisplayFormat) : symbol.Name;
            string projectName = Trimmed(candidate.Project.Name);
            return new(verdict.Group, candidate.Kind, candidate.TypeKind, symbol.Name, display, container, AccessibilityText(symbol), verdict.Reason, verdict.Where,
                location.SourceTree!.FilePath, line.Line + 1, line.Character + 1, location.SourceSpan.Start, location.SourceSpan.Length,
                candidate.Project.FilePath ?? "", projectName, symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString(), verdict.CanRemove);
        }

        private static string AccessibilityText(ISymbol symbol) => symbol.DeclaredAccessibility switch
        {
            Microsoft.CodeAnalysis.Accessibility.Public => "public",
            Microsoft.CodeAnalysis.Accessibility.Internal => "internal",
            Microsoft.CodeAnalysis.Accessibility.Protected => "protected",
            Microsoft.CodeAnalysis.Accessibility.ProtectedOrInternal => "protected internal",
            Microsoft.CodeAnalysis.Accessibility.ProtectedAndInternal => "private protected",
            _ => "private"
        };
    }
}
