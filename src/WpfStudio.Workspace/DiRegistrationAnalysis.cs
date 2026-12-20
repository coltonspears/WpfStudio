using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.DiRegistrationTypes;

namespace WpfStudio.Workspace;

/// <summary>
/// Matches constructors against registrations and finds what is wrong: parameters nothing registers, singletons holding scoped
/// services, constructor cycles, registrations made twice the same way and services nothing asks for.
/// <para>A constructor gets the registrations of its own collection. Only when that collection has none does a registration made in
/// another one count: two methods can fill one collection through a field the finder does not follow, and a false "not registered" is
/// worse than a missed one. The constructor tree, captive and circular dependencies all follow these same edges.</para>
/// </summary>
internal sealed class DiRegistrationAnalysis
{
    private readonly List<DiRegistrationPlaced> _placed;
    private readonly HashSet<string> _available;
    private readonly Dictionary<(string Service, string Key), List<DiRegistrationPlaced>> _byService = [];
    private readonly Dictionary<string, List<DiRegistrationPlaced>> _anyKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DiRegistrationPlaced>> _keyed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DiRegistrationPlaced>> _open = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (List<DiRegistrationParameter> Contracts, List<Location?> Locations, HashSet<int> Lists)> _parameters = [];
    private readonly string? _helper;
    private readonly DiRegistrationPlaced? _scanning;

    public DiRegistrationAnalysis(List<DiRegistrationPlaced> placed, HashSet<string> available, List<DiRegistrationFoundUse> uses)
    {
        _placed = placed;
        _available = available;
        Uses = uses;
        foreach (var entry in placed.Where(entry => entry.Active && entry.Service is not null))
        {
            if (entry.Call.Kind == DiRegistrationKinds.OpenGeneric && entry.Call.Key is null) Add(_open, entry.ServiceKey, entry);
            else if (entry.Call.Key is { Any: true }) Add(_anyKey, entry.ServiceKey, entry);
            else
            {
                if (!_byService.TryGetValue((entry.ServiceKey, entry.KeyGroup), out var list)) _byService[(entry.ServiceKey, entry.KeyGroup)] = list = [];
                list.Add(entry);
            }
            if (entry.Call.Key is not null) Add(_keyed, entry.ServiceKey, entry);
        }
        _helper = placed.FirstOrDefault(entry => entry.Call.Kind is DiRegistrationKinds.Helper or DiRegistrationKinds.Scanning)?.Call.Method;
        _scanning = placed.FirstOrDefault(entry => entry.Call.CoversSource);
        static void Add(Dictionary<string, List<DiRegistrationPlaced>> map, string key, DiRegistrationPlaced entry)
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            list.Add(entry);
        }
    }

    public List<DiRegistrationFoundUse> Uses { get; }

    public IReadOnlyList<DiRegistrationParameter> ParametersOf(DiRegistrationPlaced entry) => _parameters.TryGetValue(entry.Id, out var found) ? found.Contracts : [];

    // ------------------------------------------------------------------ Constructors

    public void ResolveConstructors(CancellationToken cancellationToken)
    {
        foreach (var entry in _placed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Call.Kind is not (DiRegistrationKinds.Type or DiRegistrationKinds.OpenGeneric) || entry.Implementation is not INamedTypeSymbol type) continue;
            if (entry.Call.Kind == DiRegistrationKinds.OpenGeneric) type = type.OriginalDefinition;
            if (type.IsAbstract || type.TypeKind is not (TypeKind.Class or TypeKind.Struct)) continue;
            // The container takes the longest public constructor it can satisfy; when none can be, the one closest to it is shown.
            var options = type.InstanceConstructors.Where(constructor => constructor.DeclaredAccessibility == Accessibility.Public)
                .Select(constructor => (Constructor: constructor, Parameters: constructor.Parameters.Select(parameter => Resolve(parameter, parameter.Type, DiRegistrationUseReader.KeyedServiceKey(parameter), entry)).ToArray()))
                .ToArray();
            if (options.Length == 0) continue;
            var chosen = options.Where(option => option.Parameters.All(parameter => parameter.Status != DiRegistrationStatuses.NotRegistered))
                .OrderByDescending(option => option.Parameters.Length).Select(option => (option.Constructor, option.Parameters)).FirstOrDefault();
            if (chosen.Constructor is null)
                chosen = options.OrderBy(option => option.Parameters.Count(parameter => parameter.Status == DiRegistrationStatuses.NotRegistered))
                    .ThenByDescending(option => option.Parameters.Length).Select(option => (option.Constructor, option.Parameters)).First();
            var contracts = new List<DiRegistrationParameter>();
            var locations = new List<Location?>();
            var lists = new HashSet<int>();
            for (int i = 0; i < chosen.Parameters.Length; i++)
            {
                var parameter = chosen.Constructor.Parameters[i];
                var resolved = chosen.Parameters[i];
                var location = parameter.Locations.FirstOrDefault(place => place.IsInSource);
                locations.Add(location);
                if (resolved.List) lists.Add(i);
                contracts.Add(new(parameter.Name, Display(parameter.Type), Key(parameter.Type), resolved.Status, resolved.Ids,
                    location is null ? null : ToSource(location, parameter.Name), resolved.Note, DiRegistrationUseReader.KeyedServiceKey(parameter)?.Text, resolved.List));
            }
            _parameters[entry.Id] = (contracts, locations, lists);
        }
    }

    private sealed record Resolution(string Status, IReadOnlyList<int> Ids, string? Note = null, bool List = false);

    /// <summary>What the container gives a parameter of <paramref name="type"/> in <paramref name="owner"/>'s constructor, or a GetRequiredService call.</summary>
    private Resolution Resolve(IParameterSymbol? parameter, ITypeSymbol type, DiRegistrationKeyInfo? key, DiRegistrationPlaced? owner)
    {
        if (parameter?.GetAttributes().Any(attribute => attribute.AttributeClass?.Name == "ServiceKeyAttribute") == true)
            return new(DiRegistrationStatuses.Supplied, [], "The container passes the key the service was resolved with.");
        string serviceKey = Key(type);
        if (key is not null)
        {
            if (key.Identity is null) return new(DiRegistrationStatuses.CannotTell, [], $"The key {key.Text} is not a constant, so its registration cannot be matched.");
            var matches = Ordered(Mine([.. _byService.GetValueOrDefault((serviceKey, key.Group)) ?? [], .. _anyKey.GetValueOrDefault(serviceKey) ?? []], owner), owner);
            if (matches.Length > 0) return new(DiRegistrationStatuses.Registered, matches);
            if (_keyed.GetValueOrDefault(serviceKey)?.Any(entry => entry.Call.Key?.Identity is null && !entry.Call.Key!.Any) == true)
                return new(DiRegistrationStatuses.CannotTell, [], "Some registrations of it use a key that is not a constant.");
        }
        else
        {
            var exact = _byService.GetValueOrDefault((serviceKey, "")) ?? [];
            var open = type is INamedTypeSymbol { IsGenericType: true, IsUnboundGenericType: false } generic ? _open.GetValueOrDefault(DefinitionKey(generic)) ?? [] : [];
            // The owner's own collection first, an exact registration before an open generic one; another collection's only when its own has neither.
            (List<DiRegistrationPlaced> Candidates, bool Open)[] steps = [(Own(exact, owner), false), (Own(open, owner), true), (exact, false), (open, true)];
            foreach (var (candidates, isOpen) in steps)
            {
                if (candidates.Count == 0) continue;
                var ids = Ordered(candidates, owner);
                return isOpen ? new(DiRegistrationStatuses.Registered, ids, $"Through the open generic registration of {Display(candidates[^1].Service!)}.")
                    : new(DiRegistrationStatuses.Registered, ids);
            }
            if (IsContainerService(type)) return new(DiRegistrationStatuses.Supplied, [], "The container supplies it.");
            if (EnumerableElement(type) is { } element)
            {
                List<DiRegistrationPlaced> every = [.. _byService.GetValueOrDefault((Key(element), "")) ?? [],
                    .. element is INamedTypeSymbol { IsGenericType: true } closed ? _open.GetValueOrDefault(DefinitionKey(closed)) ?? [] : []];
                var all = Ordered(Mine(every, owner), owner);
                return all.Length > 0 ? new(DiRegistrationStatuses.Registered, all, $"Every registration of {Display(element)}.", List: true)
                    : new(DiRegistrationStatuses.Supplied, [], $"An empty list: nothing registers {Display(element)}.", List: true);
            }
            bool host = _available.Contains(DiRegistrationReader.Host);
            if (IsLogging(type) && (host || _available.Contains(DiRegistrationReader.Logging)))
                return new(DiRegistrationStatuses.Supplied, [], host ? "The host adds logging." : "AddLogging supplies it.");
            if (IsOptions(type) && (host || _available.Contains(DiRegistrationReader.Options)))
                return new(DiRegistrationStatuses.Supplied, [], host ? "The host adds options." : "Options are added, which supplies it.");
            if (_available.Contains(DiRegistrationReader.Service(serviceKey)))
                return new(DiRegistrationStatuses.Supplied, [], NeedsCall.TryGetValue(serviceKey, out var adds) && !adds.Contains(' ') ? $"{adds} registers it." : "A framework Add… call registers it.");
            if (host && IsHostService(type, _available.Contains(DiRegistrationReader.WebHost))) return new(DiRegistrationStatuses.Supplied, [], "The host registers it.");
            if (owner?.Call.TypedHttpClient == true && IsNamed(type, "System.Net.Http", "HttpClient"))
                return new(DiRegistrationStatuses.Supplied, [], "The HTTP client factory gives a typed client its HttpClient.");
            if (_available.Contains(DiRegistrationReader.HttpClient) && type.Name is "IHttpClientFactory" or "IHttpMessageHandlerFactory" && Namespace(type) == "System.Net.Http")
                return new(DiRegistrationStatuses.Supplied, [], "AddHttpClient supplies it.");
            if (type.Name == "DbContextOptions" && Namespace(type) == "Microsoft.EntityFrameworkCore"
                && (type is INamedTypeSymbol { Arity: 1 } options ? _available.Contains(DiRegistrationReader.DbContext(Key(options.TypeArguments[0]))) : owner?.Call.Method.StartsWith("AddDbContext", StringComparison.Ordinal) == true))
                return new(DiRegistrationStatuses.Supplied, [], "AddDbContext supplies the context's options.");
            if (_available.Contains(DiRegistrationReader.DbContext(serviceKey))) return new(DiRegistrationStatuses.Supplied, [], "AddDbContextFactory registers it.");
        }
        if (parameter is { HasExplicitDefaultValue: true }) return new(DiRegistrationStatuses.Optional, [], "Nothing registers it, so the default value is used.");
        if (ContainsTypeParameter(type)) return new(DiRegistrationStatuses.CannotTell, [], "It depends on the type argument the open generic is resolved with.");
        if (!InSource(type) && _helper is not null) return new(DiRegistrationStatuses.CannotTell, [], $"{_helper} may register it: the finder cannot follow that call.");
        if (InSource(type) && _scanning is not null)
            return new(DiRegistrationStatuses.CannotTell, [], $"{_scanning.Call.Method} at {DiRegistrationFinder.Place(_scanning.Call.Location)} may register it.");
        // A host registers more framework services than the finder knows of; only those known to need their own call are certain.
        if (key is null && _available.Contains(DiRegistrationReader.Host) && IsFrameworkType(type) && !NeedsCall.ContainsKey(serviceKey))
            return new(DiRegistrationStatuses.CannotTell, [], "The host may register it: the finder knows only part of what a host adds.");
        if (key is null && NeedsCall.TryGetValue(serviceKey, out var call))
            return new(DiRegistrationStatuses.NotRegistered, [], $"Nothing registers {Display(type)}: {call} does, and no host adds it.");
        return new(DiRegistrationStatuses.NotRegistered, [], key is null ? $"Nothing registers {Display(type)}." : $"Nothing registers {Display(type)} with the key {key.Text}.");
    }

    /// <summary>
    /// The registrations a constructor in <paramref name="owner"/>'s collection gets: those of its own collection when it has any. The
    /// union of every collection is only the fallback, for wiring the finder cannot tie to one collection, so that an independent
    /// container (a test's) never adds an edge to the owner's graph, while a registration made elsewhere still avoids a false "not registered".
    /// </summary>
    private static List<DiRegistrationPlaced> Mine(List<DiRegistrationPlaced> entries, DiRegistrationPlaced? owner) => Own(entries, owner) is { Count: > 0 } own ? own : entries;

    private static List<DiRegistrationPlaced> Own(List<DiRegistrationPlaced> entries, DiRegistrationPlaced? owner) =>
        owner is null ? [] : [.. entries.Where(entry => entry.Root == owner.Root)];

    /// <summary>The ids of registrations, those of other collections first, so the last one is the winner in the owner's own collection.</summary>
    private static int[] Ordered(List<DiRegistrationPlaced>? entries, DiRegistrationPlaced? owner) => entries is null ? []
        : [.. entries.OrderBy(entry => owner is not null && entry.Root == owner.Root ? 1 : 0).ThenBy(entry => entry.Root.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Root.Start).ThenBy(entry => entry.Order).Select(entry => entry.Id)];

    // ------------------------------------------------------------------ Problems

    public IReadOnlyList<DiRegistrationProblem> Problems(CancellationToken cancellationToken)
    {
        var problems = new List<DiRegistrationProblem>();
        // Without a single registration there is no container to check against: GetRequiredService may be another provider's.
        if (!_placed.Any(entry => entry.Service is not null)) return problems;
        var byId = _placed.ToDictionary(entry => entry.Id);
        NotRegistered(problems, cancellationToken);
        Captive(problems, byId, cancellationToken);
        Circular(problems, byId, cancellationToken);
        Duplicates(problems);
        Unused(problems);
        return problems;
    }

    private void NotRegistered(List<DiRegistrationProblem> problems, CancellationToken cancellationToken)
    {
        var reported = new HashSet<(string?, string)>();
        foreach (var entry in _placed.Where(entry => entry.Active && entry.Implementation is not null && InSource(entry.Implementation)))
        {
            if (!_parameters.TryGetValue(entry.Id, out var parameters)) continue;
            for (int i = 0; i < parameters.Contracts.Count; i++)
            {
                var parameter = parameters.Contracts[i];
                if (parameter.Status != DiRegistrationStatuses.NotRegistered || !reported.Add((entry.ImplementationKey, parameter.Name))) continue;
                var registration = ToSource(entry.Call.Location, entry.Call.Method);
                problems.Add(new(DiRegistrationProblemKinds.NotRegistered, Display(entry.Service!),
                    $"{Display(entry.Implementation!)} takes {parameter.Type} {parameter.Name}, and {Lower(parameter.Note)} Resolving {Display(entry.Service!)} fails.",
                    parameters.Locations[i] is { } place ? ToSource(place, parameter.Name) : registration, registration, entry.Id));
            }
        }
        foreach (var use in Uses.Where(use => use.Kind == DiRegistrationUseKinds.GetRequiredService))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resolved = Resolve(null, use.Type, use.Key, null);
            if (resolved.Status != DiRegistrationStatuses.NotRegistered) continue;
            var declared = use.Type.OriginalDefinition.Locations.FirstOrDefault(location => location.IsInSource);
            problems.Add(new(DiRegistrationProblemKinds.NotRegistered, Display(use.Type), $"{use.Display} throws: {Lower(resolved.Note)}",
                ToSource(use.Location, use.Display), declared is null ? null : ToSource(declared, Display(use.Type))));
        }
    }

    /// <summary>A singleton keeps what its constructor received for the life of the app, so a scoped service it reaches, directly or through transients, outlives its scope.</summary>
    private void Captive(List<DiRegistrationProblem> problems, Dictionary<int, DiRegistrationPlaced> byId, CancellationToken cancellationToken)
    {
        var reported = new HashSet<(string?, string)>();
        foreach (var singleton in _placed.Where(entry => entry.Active && entry.Call.Lifetime == "Singleton" && _parameters.ContainsKey(entry.Id)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var visited = new HashSet<int> { singleton.Id };
            Visit(singleton, [singleton]);
            void Visit(DiRegistrationPlaced current, List<DiRegistrationPlaced> chain)
            {
                foreach (var target in Dependencies(current, byId))
                {
                    if (target.Call.Lifetime == "Scoped")
                    {
                        if (!reported.Add((singleton.ImplementationKey, target.ServiceKey))) continue;
                        var path = string.Join(" → ", chain.Append(target).Select(Named));
                        problems.Add(new(DiRegistrationProblemKinds.Captive, Display(singleton.Service!),
                            $"{Display(singleton.Implementation!)} is a singleton and takes {Display(target.Service!)}, which is scoped ({path}). It keeps the first scope's instance for the life of the app.",
                            ToSource(singleton.Call.Location, singleton.Call.Method), ToSource(target.Call.Location, target.Call.Method), singleton.Id));
                    }
                    else if (target.Call.Lifetime == "Transient" && _parameters.ContainsKey(target.Id) && visited.Add(target.Id))
                        Visit(target, [.. chain, target]);
                }
            }
        }
    }

    /// <summary>A chain of constructors that comes back to where it started: resolving any of them fails.</summary>
    private void Circular(List<DiRegistrationProblem> problems, Dictionary<int, DiRegistrationPlaced> byId, CancellationToken cancellationToken)
    {
        var state = new Dictionary<int, int>(); // 1 on the path, 2 done
        var path = new List<DiRegistrationPlaced>();
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var start in _placed.Where(entry => entry.Active && _parameters.ContainsKey(entry.Id)))
            if (!state.ContainsKey(start.Id)) Visit(start);

        void Visit(DiRegistrationPlaced current)
        {
            cancellationToken.ThrowIfCancellationRequested();
            state[current.Id] = 1;
            path.Add(current);
            foreach (var next in Dependencies(current, byId))
            {
                if (!state.TryGetValue(next.Id, out var mark))
                {
                    if (_parameters.ContainsKey(next.Id)) Visit(next);
                }
                else if (mark == 1)
                {
                    var cycle = path.Skip(path.IndexOf(next)).ToList();
                    // One report per cycle, however it was entered: start at the implementation that sorts first.
                    int first = cycle.IndexOf(cycle.OrderBy(entry => entry.ImplementationKey, StringComparer.Ordinal).First());
                    cycle = [.. cycle.Skip(first), .. cycle.Take(first)];
                    if (!reported.Add(string.Join("|", cycle.Select(entry => entry.ImplementationKey)))) continue;
                    var text = string.Join(" → ", cycle.Append(cycle[0]).Select(entry => Display(entry.Implementation!)));
                    problems.Add(new(DiRegistrationProblemKinds.Circular, Display(cycle[0].Service!),
                        $"{text}: each constructor asks for the next, so resolving any of them fails.",
                        ToSource(cycle[0].Call.Location, cycle[0].Call.Method), ToSource(cycle[1 % cycle.Count].Call.Location, cycle[1 % cycle.Count].Call.Method), cycle[0].Id));
                }
            }
            path.RemoveAt(path.Count - 1);
            state[current.Id] = 2;
        }
    }

    /// <summary>What a constructor gets: the winning registration of each parameter, and every registration for an IEnumerable.</summary>
    private IEnumerable<DiRegistrationPlaced> Dependencies(DiRegistrationPlaced entry, Dictionary<int, DiRegistrationPlaced> byId)
    {
        if (!_parameters.TryGetValue(entry.Id, out var parameters)) yield break;
        for (int i = 0; i < parameters.Contracts.Count; i++)
        {
            var ids = parameters.Contracts[i].Registrations;
            if (ids.Count == 0) continue;
            if (parameters.Lists.Contains(i))
            {
                foreach (var id in ids) yield return byId[id];
            }
            else yield return byId[ids[^1]];
        }
    }

    private void Duplicates(List<DiRegistrationProblem> problems)
    {
        var groups = _placed.Where(entry => entry.Active && entry.Call.Kind is DiRegistrationKinds.Type or DiRegistrationKinds.OpenGeneric && entry.Call.Mode != DiRegistrationMode.TryAddEnumerable)
            .GroupBy(entry => (entry.Root, entry.ServiceKey, entry.KeyGroup, entry.ImplementationKey, entry.Call.Lifetime));
        foreach (var group in groups)
        {
            var list = group.OrderBy(entry => entry.Order).ToList();
            for (int i = 1; i < list.Count; i++)
                problems.Add(new(DiRegistrationProblemKinds.Duplicate, Display(list[i].Service!),
                    $"{Display(list[i].Service!)} → {Display(list[i].Implementation!)} ({list[i].Call.Lifetime}) is registered again the same way, in {list[i].Root.Name}. IEnumerable<{Display(list[i].Service!)}> returns it twice.",
                    ToSource(list[i].Call.Location, list[i].Call.Method), ToSource(list[0].Call.Location, list[0].Call.Method), list[i].Id));
        }
    }

    /// <summary>Registrations of the solution's own types that nothing asks for. Reflection, XAML or a type name in a string can still use them.</summary>
    private void Unused(List<DiRegistrationProblem> problems)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var use in Uses)
        {
            used.Add(Key(use.Type));
            if (use.Type is INamedTypeSymbol { IsGenericType: true } generic) used.Add(DefinitionKey(generic));
        }
        foreach (var group in _placed.Where(entry => entry.Service is not null && entry.Call.Kind is not (DiRegistrationKinds.Helper or DiRegistrationKinds.Scanning)).GroupBy(entry => entry.ServiceKey))
        {
            var first = group.FirstOrDefault(entry => entry.Active);
            if (first is null || used.Contains(group.Key) || !InSource(first.Service!)) continue;
            if (first.Service!.AllInterfaces.Any(type => type.Name == "IHostedService")) continue;
            problems.Add(new(DiRegistrationProblemKinds.Unused, Display(first.Service!),
                $"Nothing in the solution asks for {Display(first.Service!)}: no constructor takes it and no GetService call names it. Reflection, XAML or a type name in a string can still use it.",
                ToSource(first.Call.Location, first.Call.Method), first.Implementation?.OriginalDefinition.Locations.FirstOrDefault(location => location.IsInSource) is { } declared ? ToSource(declared) : null, first.Id));
        }
    }

    private static string Named(DiRegistrationPlaced entry) => $"{Display(entry.Implementation ?? entry.Service!)} ({entry.Call.Lifetime?.ToLowerInvariant() ?? "lifetime unknown"})";

    private static string Lower(string? note) => string.IsNullOrEmpty(note) ? "" : char.ToLowerInvariant(note[0]) + note[1..];
}
