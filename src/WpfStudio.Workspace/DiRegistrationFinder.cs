using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.DiRegistrationTypes;

namespace WpfStudio.Workspace;

/// <summary>
/// The solution's dependency-injection wiring as the compiler sees it. Registration calls are read per method and followed into the
/// solution's own helpers; each method nobody else follows into is one collection (a "composition"), whose calls are placed in the
/// order they run, so the last of several wins and a TryAdd after another is a no-op. Then each implementation's constructor is matched
/// against what is registered, and the places that ask for services are found.
/// <para>When unsure it says "cannot tell" rather than "not registered": a helper the finder cannot follow, or registration by scanning,
/// may register what looks missing.</para>
/// </summary>
public static class DiRegistrationFinder
{
    private const int ParallelDocuments = 4;

    /// <summary>
    /// Text that a registration in a file which never says "service" must contain: a framework registration method called on a
    /// collection (.Add…, .TryAdd…, .Replace, .RemoveAll, .Insert, .Scan) or a host being built.
    /// </summary>
    private static readonly string[] RegistrationStems = [".Add", ".TryAdd", ".Replace", ".RemoveAll", ".Insert", ".Scan", "Host", "WebApplication", "ConfigureWeb"];

    public static async Task<DiRegistrationReport> FindAsync(Solution solution, DiRegistrationRequest request, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        // A project with several target frameworks is loaded once for each; its code is the same.
        var projects = solution.Projects.Where(project => project.Language == LanguageNames.CSharp)
            .GroupBy(project => project.FilePath ?? project.Id.Id.ToString(), StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToArray();
        var limits = new List<string>();
        int skipped = solution.Projects.Where(project => project.Language != LanguageNames.CSharp).Select(project => project.FilePath ?? project.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (skipped > 0) limits.Add(skipped == 1 ? "1 project is not C#, so its registrations are not read" : $"{skipped} projects are not C#, so their registrations are not read");
        var projectList = projects.Select(project => new DiRegistrationProject(project.Name, project.FilePath ?? project.Name)).ToArray();
        if (projects.Length == 0) return new(false, [], [], [], [], limits, clock.ElapsedMilliseconds, Status: "The loaded solution has no C# project.");
        var documents = projects.SelectMany(project => project.Documents.Where(document => document.FilePath is not { } path || !ToolkitMembers.IsGeneratedPath(path) && !GeneratedPaths.IsIntermediate(path))
            .Select(document => (Project: project, Document: document))).ToArray();

        // 1. Registration calls, per method.
        var available = new ConcurrentDictionary<string, byte>();
        var units = new ConcurrentDictionary<(string, int), DiRegistrationUnit>();
        var registrationSpans = new ConcurrentDictionary<string, IReadOnlyList<TextSpan>>(StringComparer.OrdinalIgnoreCase);
        // Files that name a service collection are read first; they declare every helper that takes one, whose names a file that calls
        // such a helper must then contain. The rest is read only when its text holds a registration method's name or such a helper's:
        // a file can register through a field declared in another part of its class without ever saying "service".
        var helpers = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        var later = new ConcurrentBag<(Project Project, Document Document)>();
        await Parallel.ForEachAsync(documents, new ParallelOptions { MaxDegreeOfParallelism = ParallelDocuments, CancellationToken = cancellationToken }, async (item, token) =>
        {
            var text = (await item.Document.GetTextAsync(token).ConfigureAwait(false)).ToString();
            if (!text.Contains("ervice", StringComparison.OrdinalIgnoreCase))
            {
                later.Add(item);
                return;
            }
            await ReadRegistrationsAsync(item.Project, item.Document, collectHelpers: true, token).ConfigureAwait(false);
        }).ConfigureAwait(false);
        var stems = RegistrationStems.Concat(helpers.Keys).ToArray();
        await Parallel.ForEachAsync(later, new ParallelOptions { MaxDegreeOfParallelism = ParallelDocuments, CancellationToken = cancellationToken }, async (item, token) =>
        {
            var text = (await item.Document.GetTextAsync(token).ConfigureAwait(false)).ToString();
            if (stems.Any(stem => text.Contains(stem, StringComparison.Ordinal))) await ReadRegistrationsAsync(item.Project, item.Document, collectHelpers: false, token).ConfigureAwait(false);
        }).ConfigureAwait(false);

        async Task ReadRegistrationsAsync(Project project, Document document, bool collectHelpers, CancellationToken token)
        {
            if (await document.GetSyntaxRootAsync(token).ConfigureAwait(false) is not { } root
                || await document.GetSemanticModelAsync(token).ConfigureAwait(false) is not { } model) return;
            var reader = new DiRegistrationReader(project, model, token) { Available = available };
            reader.Read(root);
            foreach (var unit in reader.Units.Values.Where(unit => unit.Events.Count > 0)) units[unit.Id] = unit;
            if (reader.RegistrationSpans.Count > 0) registrationSpans[root.SyntaxTree.FilePath] = reader.RegistrationSpans;
            if (!collectHelpers) return;
            foreach (var declaration in root.DescendantNodes().Where(node => node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax))
                if (model.GetDeclaredSymbol(declaration, token) is IMethodSymbol { Parameters.Length: > 0 } method && method.Parameters.Any(parameter => IsCollection(parameter.Type)))
                    helpers[method.Name] = 0;
        }

        // 2. Each collection's registrations in the order they run, through the helpers they call.
        var placed = new List<DiRegistrationPlaced>();
        int unresolved = 0;
        var followed = units.Values.SelectMany(unit => unit.Events.Select(item => item.Event).OfType<DiRegistrationFollow>())
            .Select(follow => (follow.TargetPath, follow.TargetStart)).Where(units.ContainsKey).ToHashSet();
        var visited = new HashSet<(string, int)>();
        var ordered = units.Values.OrderBy(unit => unit.Path, StringComparer.OrdinalIgnoreCase).ThenBy(unit => unit.Start).ToArray();
        // Methods nobody follows into are where collections are filled; a set of helpers that only call each other comes last.
        foreach (var root in ordered.Where(unit => !followed.Contains(unit.Id)).Concat(ordered.Where(unit => followed.Contains(unit.Id))))
        {
            if (visited.Contains(root.Id)) continue;
            var sequence = new List<DiRegistrationPlaced>();
            Expand(units, root, root, [], [], [root.Id], sequence, ref unresolved);
            visited.Add(root.Id);
            MarkVisited(root, units, visited);
            PlaceInOrder(sequence);
            placed.AddRange(sequence);
        }
        if (unresolved > 0) limits.Add(unresolved == 1 ? "1 registration in a generic helper nobody calls was left out" : $"{unresolved} registrations in generic helpers nobody calls were left out");

        // Rows, sorted for the list: by service, then by collection and order. Ids follow that order.
        placed = [.. placed.OrderBy(entry => entry.Service is null ? 1 : 0).ThenBy(entry => entry.Service is null ? entry.Call.Method : Display(entry.Service), StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.ServiceKey, StringComparer.Ordinal).ThenBy(entry => entry.KeyGroup, StringComparer.Ordinal)
            .ThenBy(entry => entry.Root.Path, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Root.Start).ThenBy(entry => entry.Order)];
        for (int i = 0; i < placed.Count; i++) placed[i].Id = i;

        // 3. What asks for the registered services.
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in placed)
        {
            if (entry.Service is { } service) names.Add(service.OriginalDefinition.Name);
            if (entry.Implementation is { } implementation) names.Add(implementation.OriginalDefinition.Name);
        }
        var uses = new ConcurrentBag<DiRegistrationFoundUse>();
        var resolvers = new ConcurrentBag<(IMethodSymbol Method, int Ordinal)>();
        var genericCalls = new ConcurrentBag<(IMethodSymbol Method, Location Location, string Display)>();
        var dynamic = new ConcurrentBag<Location>();
        if (names.Count > 0)
            await Parallel.ForEachAsync(documents, new ParallelOptions { MaxDegreeOfParallelism = ParallelDocuments, CancellationToken = cancellationToken }, async (item, token) =>
            {
                if (await item.Document.GetSyntaxRootAsync(token).ConfigureAwait(false) is not { } root
                    || await item.Document.GetSemanticModelAsync(token).ConfigureAwait(false) is not { } model) return;
                var spans = registrationSpans.GetValueOrDefault(root.SyntaxTree.FilePath) ?? [];
                var reader = new DiRegistrationUseReader(model, names, spans, token);
                reader.Read(root);
                foreach (var use in reader.Uses) uses.Add(use);
                foreach (var resolver in reader.Resolvers) resolvers.Add(resolver);
                foreach (var call in reader.GenericCalls) genericCalls.Add(call);
                foreach (var location in reader.DynamicResolutions) dynamic.Add(location);
            }).ConfigureAwait(false);
        var found = uses.ToList();
        var resolving = Resolving(resolvers);
        foreach (var (method, location, display) in genericCalls)
        {
            var definition = method.OriginalDefinition;
            for (int i = 0; i < method.TypeArguments.Length; i++)
            {
                if (method.TypeArguments[i] is ITypeParameterSymbol || method.TypeArguments[i].TypeKind == TypeKind.Error) continue;
                bool resolves = resolving.Contains((definition, i));
                found.Add(new(method.TypeArguments[i], DiRegistrationUseKinds.Generic, resolves ? $"{display}, which asks the container for it" : display, location, null, method));
            }
        }
        var dynamicPlaces = dynamic.OrderBy(location => location.SourceTree?.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(location => location.SourceSpan.Start).ToArray();
        if (dynamicPlaces.Length > 0)
            limits.Add($"{Count(dynamicPlaces.Length, "GetService call")} name the type in a variable ({Place(dynamicPlaces[0])}{(dynamicPlaces.Length > 1 ? " and others" : "")}), so any service may be asked for there");

        // 4. Constructors, problems and the report.
        var analysis = new DiRegistrationAnalysis(placed, available.Keys.ToHashSet(StringComparer.Ordinal), found);
        analysis.ResolveConstructors(cancellationToken);
        var problems = analysis.Problems(cancellationToken);
        foreach (var entry in placed.Where(entry => entry.Call.Kind is DiRegistrationKinds.Scanning or DiRegistrationKinds.Helper).DistinctBy(entry => entry.Call.Location))
            limits.Add(entry.Call.Kind == DiRegistrationKinds.Scanning
                ? $"{entry.Call.Method} at {Place(entry.Call.Location)} registers by scanning: what it could cover is marked \"cannot tell\""
                : $"{entry.Call.Method} at {Place(entry.Call.Location)} cannot be followed: what it may register is marked \"cannot tell\"");

        bool truncated = placed.Count > request.MaximumRegistrations;
        var rows = placed.Take(Math.Max(0, request.MaximumRegistrations)).Select(entry => Row(entry, solution, analysis)).ToArray();
        var registeredKeys = placed.Where(entry => entry.Service is not null).Select(entry => entry.ServiceKey).ToHashSet(StringComparer.Ordinal);
        var useRows = analysis.Uses.Select(use => UseRow(use, registeredKeys)).OfType<DiRegistrationUse>()
            .DistinctBy(use => (use.ServiceKey, use.Location.Path, use.Location.Start, use.Kind)).ToArray();
        truncated |= useRows.Length > request.MaximumUses;
        if (truncated) limits.Add("The list was cut short: the solution has more registrations or uses than are shown");
        if (placed.Count == 0) limits.Add("No call that registers a service was found. Registrations must be made on an IServiceCollection to be listed");
        return new(true, rows, [.. useRows.Take(Math.Max(0, request.MaximumUses))], problems, projectList, limits, clock.ElapsedMilliseconds, truncated);
    }

    private static void Expand(ConcurrentDictionary<(string, int), DiRegistrationUnit> units, DiRegistrationUnit unit, DiRegistrationUnit root, ImmutableArray<ITypeSymbol> arguments, ImmutableList<DiRegistrationFollow> through,
        ImmutableHashSet<(string, int)> stack, List<DiRegistrationPlaced> sequence, ref int unresolved)
    {
        foreach (var (_, item) in unit.Events.OrderBy(item => item.Position))
        {
            if (item is DiRegistrationCall call)
            {
                var service = call.Service is null ? null : Substitute(call.Service, arguments);
                var implementation = call.Implementation is null ? null : Substitute(call.Implementation, arguments);
                if (ContainsTypeParameter(service) || ContainsTypeParameter(implementation))
                {
                    unresolved++;
                    continue;
                }
                sequence.Add(new() { Call = call, Service = service, Implementation = implementation, Through = through, Root = root });
            }
            else if (item is DiRegistrationFollow follow && units.TryGetValue((follow.TargetPath, follow.TargetStart), out var target) && !stack.Contains(target.Id))
            {
                var inner = follow.TypeArguments.IsDefaultOrEmpty ? follow.TypeArguments : [.. follow.TypeArguments.Select(argument => Substitute(argument, arguments))];
                Expand(units, target, root, inner, through.Add(follow), stack.Add(target.Id), sequence, ref unresolved);
            }
        }
    }

    private static void MarkVisited(DiRegistrationUnit unit, ConcurrentDictionary<(string, int), DiRegistrationUnit> units, HashSet<(string, int)> visited)
    {
        foreach (var follow in unit.Events.Select(item => item.Event).OfType<DiRegistrationFollow>())
            if (units.TryGetValue((follow.TargetPath, follow.TargetStart), out var target) && visited.Add(target.Id)) MarkVisited(target, units, visited);
    }

    /// <summary>Gives each registration of one collection its order and its role among the others of its service and key.</summary>
    internal static void PlaceInOrder(List<DiRegistrationPlaced> sequence)
    {
        var active = new Dictionary<(string, string), List<DiRegistrationPlaced>>();
        for (int i = 0; i < sequence.Count; i++)
        {
            var entry = sequence[i];
            entry.Order = i + 1;
            if (entry.Service is null || entry.Call.Kind is DiRegistrationKinds.Scanning or DiRegistrationKinds.Helper)
            {
                entry.Role = DiRegistrationRoles.Unknown;
                continue;
            }
            var id = (entry.ServiceKey, entry.KeyGroup);
            if (!active.TryGetValue(id, out var list)) active[id] = list = [];
            switch (entry.Call.Mode)
            {
                case DiRegistrationMode.TryAdd when list.Count > 0:
                    entry.Role = DiRegistrationRoles.Ignored;
                    continue;
                case DiRegistrationMode.TryAddEnumerable when entry.ImplementationKey is { } implementation && list.Any(other => other.ImplementationKey == implementation):
                    entry.Role = DiRegistrationRoles.Ignored;
                    continue;
                case DiRegistrationMode.Replace when list.Count > 0:
                    list[0].Role = DiRegistrationRoles.Removed;
                    list.RemoveAt(0);
                    break;
                case DiRegistrationMode.RemoveAll:
                    foreach (var removed in list) removed.Role = DiRegistrationRoles.Removed;
                    list.Clear();
                    entry.Role = DiRegistrationRoles.Unknown;
                    continue;
            }
            list.Add(entry);
        }
        foreach (var list in active.Values)
            for (int i = 0; i < list.Count; i++)
                list[i].Role = list.Count == 1 ? DiRegistrationRoles.Only : i == list.Count - 1 ? DiRegistrationRoles.Wins : DiRegistrationRoles.Enumerable;
        // RemoveAll is an effect on the others, not a registration to list.
        sequence.RemoveAll(entry => entry.Call.Mode == DiRegistrationMode.RemoveAll);
    }

    /// <summary>The generic methods that resolve a type parameter, and the interface and base methods they implement, which callers may call instead.</summary>
    private static HashSet<(IMethodSymbol, int)> Resolving(IEnumerable<(IMethodSymbol Method, int Ordinal)> resolvers)
    {
        var set = new HashSet<(IMethodSymbol, int)>(new ResolverComparer());
        foreach (var (method, ordinal) in resolvers)
        {
            set.Add((method, ordinal));
            for (var overridden = method.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod) set.Add((overridden.OriginalDefinition, ordinal));
            foreach (var explicitly in method.ExplicitInterfaceImplementations) set.Add((explicitly.OriginalDefinition, ordinal));
            foreach (var contract in method.ContainingType.AllInterfaces.SelectMany(type => type.GetMembers(method.Name)).OfType<IMethodSymbol>())
                if (SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(contract)?.OriginalDefinition, method))
                    set.Add((contract.OriginalDefinition, ordinal));
        }
        return set;
    }

    private sealed class ResolverComparer : IEqualityComparer<(IMethodSymbol, int)>
    {
        public bool Equals((IMethodSymbol, int) x, (IMethodSymbol, int) y) => x.Item2 == y.Item2 && SymbolEqualityComparer.Default.Equals(x.Item1, y.Item1);
        public int GetHashCode((IMethodSymbol, int) obj) => HashCode.Combine(SymbolEqualityComparer.Default.GetHashCode(obj.Item1), obj.Item2);
    }

    private static DiRegistrationEntry Row(DiRegistrationPlaced entry, Solution solution, DiRegistrationAnalysis analysis)
    {
        var call = entry.Call;
        string implementation = call.Kind switch
        {
            DiRegistrationKinds.Type or DiRegistrationKinds.OpenGeneric when entry.Implementation is { } type => Display(type),
            _ => call.Text ?? call.Kind,
        };
        var path = call.Location.SourceTree?.FilePath;
        var project = path is null ? null : solution.GetDocumentIdsWithFilePath(path).Select(id => solution.GetProject(id.ProjectId)).FirstOrDefault();
        var projectPath = project?.FilePath ?? project?.Name ?? "";
        var rootProject = entry.Root.Project.FilePath ?? entry.Root.Project.Name;
        var implementationLocation = entry.Implementation?.OriginalDefinition.Locations.FirstOrDefault(location => location.IsInSource) is { } declared
            && call.Kind is DiRegistrationKinds.Type or DiRegistrationKinds.OpenGeneric or DiRegistrationKinds.Instance
            ? ToSource(declared, Display(entry.Implementation!)) : null;
        return new(entry.Id, entry.Service is null ? "" : Display(entry.Service), entry.ServiceKey, implementation, call.Kind, call.Lifetime, call.Key?.Text,
            call.Method, entry.Role, ToSource(call.Location, call.Method, projectPath, project?.Name), [.. entry.Through.Select(follow => ToSource(follow.Location, follow.Name))],
            entry.Root.Name, entry.Order, projectPath, rootProject, analysis.ParametersOf(entry), entry.ImplementationKey, implementationLocation);
    }

    private static DiRegistrationUse? UseRow(DiRegistrationFoundUse use, HashSet<string> registered)
    {
        var key = Key(use.Type);
        // A use of IRepository<Order> belongs to the open registration of IRepository<> when nothing registers the closed type.
        if (!registered.Contains(key) && use.Type is INamedTypeSymbol { IsGenericType: true } generic && registered.Contains(DefinitionKey(generic))) key = DefinitionKey(generic);
        if (!registered.Contains(key)) return null;
        return new(key, use.Kind, use.Display, ToSource(use.Location, use.Display), use.Key?.Text);
    }

    internal static string Place(Location location) => location.SourceTree is { } tree ? $"{Path.GetFileName(tree.FilePath)}:{location.GetLineSpan().StartLinePosition.Line + 1}" : "?";

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
