using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.DiRegistrationTypes;

namespace WpfStudio.Workspace;

/// <summary>
/// Reads the registration calls of one C# document: every call that receives an <c>IServiceCollection</c>, read with the compiler's
/// binding (a method merely named AddSingleton does not count), and calls into the solution's own helpers, which are followed later.
/// </summary>
internal sealed partial class DiRegistrationReader(Project project, SemanticModel model, CancellationToken cancellationToken)
{
    /// <summary>Services a framework call makes available without listing them: logging, options, the HTTP client factory, a host.</summary>
    public ConcurrentDictionary<string, byte> Available { get; init; } = new();
    public Dictionary<(string, int), DiRegistrationUnit> Units { get; } = [];
    /// <summary>The spans of registration calls, so a typeof inside one is not taken for a use.</summary>
    public List<TextSpan> RegistrationSpans { get; } = [];

    public const string Logging = "logging", Options = "options", HttpClient = "http", Host = "host", WebHost = "web";
    public static string DbContext(string key) => "db:" + key;
    /// <summary>A framework service an Add… call registers without a row, such as IMemoryCache by AddMemoryCache.</summary>
    public static string Service(string key) => "service:" + key;

    [GeneratedRegex("^(Try)?Add(Keyed)?(Singleton|Scoped|Transient)$")]
    private static partial Regex CoreMethod();

    public void Read(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (node is InvocationExpressionSyntax invocation) ReadInvocation(invocation);
            else if (node is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax && model.GetTypeInfo(node, cancellationToken).Type is { } created
                && created.Name is "HostBuilder" or "HostApplicationBuilder" && Namespace(created) == "Microsoft.Extensions.Hosting")
                Available[Host] = 0;
        }
    }

    private void ReadInvocation(InvocationExpressionSyntax invocation)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method) return;
        if (method.IsStatic && method.Name is "CreateDefaultBuilder" or "CreateApplicationBuilder" or "CreateEmptyApplicationBuilder" or "CreateBuilder" or "CreateSlimBuilder" or "CreateEmptyBuilder"
            && method.ContainingType.Name is "Host" or "WebApplication" or "WebHost")
        {
            Available[Host] = 0;
            if (method.ContainingType.Name is "WebApplication" or "WebHost") Available[WebHost] = 0;
            return;
        }
        if (method.Name is "ConfigureWebHostDefaults" or "ConfigureWebHost" && Namespace(method).StartsWith("Microsoft.", StringComparison.Ordinal))
        {
            Available[Host] = 0;
            Available[WebHost] = 0;
            return;
        }
        var definition = method.ReducedFrom ?? method;
        bool onInstance = !method.IsStatic && method.ReducedFrom is null && invocation.Expression is MemberAccessExpressionSyntax access
            && IsCollection(model.GetTypeInfo(access.Expression, cancellationToken).Type);
        if (!onInstance && !definition.Parameters.Any(parameter => IsCollection(parameter.Type))) return;
        if (model.GetOperation(invocation, cancellationToken) is not IInvocationOperation operation) return;
        var target = operation.TargetMethod;
        int position = NamePosition(invocation);
        var location = NameLocation(invocation);
        var unit = UnitOf(invocation);
        if (unit is null) return;

        if (onInstance)
        {
            // ICollection<ServiceDescriptor>.Add and IList.Insert take a descriptor; Remove and Clear are left alone.
            if (target.Name is "Add" or "Insert" && operation.Arguments.LastOrDefault() is { } descriptor)
                Add(unit, position, invocation, ReadDescriptor(descriptor.Value, target.Name, DiRegistrationMode.Add, location));
            return;
        }
        if (SourceBody(target) is { } body)
        {
            var arguments = Enumerable.SequenceEqual(target.TypeArguments, target.TypeParameters.Cast<ITypeSymbol>(), SymbolEqualityComparer.Default) ? [] : target.TypeArguments;
            unit.Events.Add((position, new DiRegistrationFollow(body.SyntaxTree.FilePath, body.SpanStart, arguments, location, target.Name)));
            return;
        }
        foreach (var call in ReadFrameworkCall(operation, target, location)) Add(unit, position, invocation, call);
    }

    private void Add(DiRegistrationUnit unit, int position, InvocationExpressionSyntax invocation, DiRegistrationCall? call)
    {
        if (call is null) return;
        unit.Events.Add((position, call));
        RegistrationSpans.Add(invocation.Span);
    }

    private IEnumerable<DiRegistrationCall> ReadFrameworkCall(IInvocationOperation operation, IMethodSymbol target, Location location)
    {
        string name = target.Name;
        bool known = Namespace(target).StartsWith(DependencyInjection, StringComparison.Ordinal);
        var core = CoreMethod().Match(name);
        if (known && core.Success)
        {
            var mode = core.Groups[1].Success ? DiRegistrationMode.TryAdd : DiRegistrationMode.Add;
            yield return Classify(name, mode, core.Groups[3].Value, target.TypeArguments, operation.Arguments, location, keyed: core.Groups[2].Success);
            yield break;
        }
        if (known && name is "Add" or "TryAdd" or "TryAddEnumerable" or "Replace")
        {
            var mode = name switch { "TryAdd" => DiRegistrationMode.TryAdd, "TryAddEnumerable" => DiRegistrationMode.TryAddEnumerable, "Replace" => DiRegistrationMode.Replace, _ => DiRegistrationMode.Add };
            var argument = operation.Arguments.FirstOrDefault(argument => argument.Parameter is { } parameter && !IsCollection(parameter.Type));
            if (argument is null) yield break;
            var value = Unwrap(argument.Value);
            IEnumerable<IOperation> descriptors = value switch
            {
                IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
                ICollectionExpressionOperation collection => collection.Elements,
                _ => [argument.Value],
            };
            foreach (var descriptor in descriptors) if (ReadDescriptor(descriptor, name, mode, location) is { } call) yield return call;
            yield break;
        }
        if (known && name is "RemoveAll" or "RemoveAllKeyed")
        {
            ITypeSymbol? service = target.TypeArguments.FirstOrDefault()
                ?? operation.Arguments.Where(argument => IsSystemType(argument.Parameter?.Type)).Select(argument => TypeOf(argument.Value)).FirstOrDefault();
            var key = operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "serviceKey") is { } keyArgument ? ReadKey(keyArgument.Value) : null;
            if (service is not null) yield return new() { Method = name, Mode = DiRegistrationMode.RemoveAll, Service = service, Kind = DiRegistrationKinds.Type, Key = key, Location = location };
            yield break;
        }
        if (known && name == "AddHostedService")
        {
            // AddHostedService<T> is TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, T>()).
            var hosted = target.OriginalDefinition.TypeParameters.FirstOrDefault()?.ConstraintTypes.FirstOrDefault(type => type.Name == "IHostedService");
            if (hosted is null || target.TypeArguments.Length != 1) yield break;
            var factory = operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Type.TypeKind == TypeKind.Delegate);
            yield return new()
            {
                Method = name, Mode = DiRegistrationMode.TryAddEnumerable, Service = hosted, Lifetime = "Singleton", Location = location,
                Implementation = target.TypeArguments[0], Kind = factory is null ? DiRegistrationKinds.Type : DiRegistrationKinds.Factory,
                Text = factory is null ? null : "factory: " + Snippet(factory.Value.Syntax),
            };
            yield break;
        }
        if (known && name == "AddHttpClient")
        {
            Available[HttpClient] = 0;
            Available[Logging] = 0;
            Available[Options] = 0;
            if (target.TypeArguments.Length == 0) yield break;
            // A typed client: TClient, or TClient implemented by TImplementation, made by the client factory for each resolve.
            var factory = operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate, Name: "Func" });
            var service = target.TypeArguments[0];
            yield return new()
            {
                Method = name, Mode = DiRegistrationMode.Add, Service = service, Lifetime = "Transient", Location = location, TypedHttpClient = true,
                Implementation = target.TypeArguments.Length > 1 ? target.TypeArguments[1] : service,
                Kind = factory is null ? DiRegistrationKinds.Type : DiRegistrationKinds.Factory, Text = factory is null ? null : "factory: " + Snippet(factory.Value.Syntax),
            };
            yield break;
        }
        if (known && name is "AddDbContext" or "AddDbContextPool" && target.TypeArguments.Length > 0)
        {
            var service = target.TypeArguments[0];
            var implementation = target.TypeArguments.Length > 1 ? target.TypeArguments[1] : service;
            string? lifetime = "Scoped";
            if (name == "AddDbContext" && operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "contextLifetime") is { ArgumentKind: not ArgumentKind.DefaultValue } chosen)
                lifetime = LifetimeOf(chosen.Value);
            Available[DbContext(Key(implementation))] = 0;
            yield return new() { Method = name, Mode = DiRegistrationMode.Add, Service = service, Implementation = implementation, Kind = DiRegistrationKinds.Type, Lifetime = lifetime, Location = location };
            yield break;
        }
        if (known && name is "AddDbContextFactory" or "AddPooledDbContextFactory" && target.TypeArguments.Length > 0)
        {
            // The factory, its options and (in recent versions) the context itself become available; none is listed as a row.
            Available[DbContext(Key(target.TypeArguments[^1]))] = 0;
            yield break;
        }
        if (known && name is "AddOptions" or "Configure" or "PostConfigure" or "ConfigureAll" or "PostConfigureAll" or "ConfigureOptions" or "AddOptionsWithValidateOnStart")
        {
            Available[Options] = 0;
            yield break;
        }
        if (known && name == "AddLogging")
        {
            Available[Logging] = 0;
            Available[Options] = 0;
            yield break;
        }
        if (known && name == "BuildServiceProvider") yield break;
        if (known && SuppliedBy(name) is { Count: > 0 } supplied)
        {
            foreach (var service in supplied) Available[Service(service)] = 0;
            yield break;
        }
        bool scanning = name == "Scan";
        yield return new()
        {
            Method = name, Kind = scanning ? DiRegistrationKinds.Scanning : DiRegistrationKinds.Helper, Location = location,
            Text = scanning ? "registers by scanning" : $"registers through {name}, which cannot be followed",
            CoversSource = scanning || MentionsTypes(operation),
        };
    }

    /// <summary>
    /// Reads a registration from the parameters its arguments go to: Type parameters are the service and then the implementation,
    /// a Func is a factory, serviceKey is the key, and any other value is the instance. Generic arguments come first.
    /// </summary>
    private DiRegistrationCall Classify(string method, DiRegistrationMode mode, string? lifetime, ImmutableArray<ITypeSymbol> typeArguments,
        ImmutableArray<IArgumentOperation> arguments, Location location, bool keyed)
    {
        ITypeSymbol? service = typeArguments.Length > 0 ? typeArguments[0] : null;
        ITypeSymbol? implementation = typeArguments.Length > 1 ? typeArguments[1] : null;
        string kind = DiRegistrationKinds.Type;
        string? text = null;
        DiRegistrationKeyInfo? key = null;
        var types = new List<ITypeSymbol?>();
        foreach (var argument in arguments)
        {
            if (argument.Parameter is not { } parameter || IsCollection(parameter.Type) || argument.ArgumentKind == ArgumentKind.DefaultValue) continue;
            if (IsSystemType(parameter.Type)) types.Add(TypeOf(argument.Value));
            else if (parameter.Name == "serviceKey") key = ReadKey(argument.Value);
            else if (IsNamed(parameter.Type, DependencyInjection, "ServiceLifetime")) lifetime = LifetimeOf(argument.Value);
            else if (parameter.Type.TypeKind == TypeKind.Delegate)
            {
                kind = DiRegistrationKinds.Factory;
                text = "factory: " + Snippet(argument.Value.Syntax);
            }
            else
            {
                kind = DiRegistrationKinds.Instance;
                var value = Unwrap(argument.Value);
                implementation ??= value.Type;
                lifetime ??= "Singleton";
                text = "instance: " + Snippet(value.Syntax);
            }
        }
        if (types.Any(type => type is null))
            return new() { Method = method, Kind = DiRegistrationKinds.Scanning, Text = "registers types it reads at run time", CoversSource = true, Location = location };
        if (types.Count > 0) service = types[0];
        if (types.Count > 1) implementation = types[1];
        if (kind == DiRegistrationKinds.Type) implementation ??= service;
        if (kind == DiRegistrationKinds.Type && IsOpen(service)) kind = DiRegistrationKinds.OpenGeneric;
        if (keyed && key is null) key = new("null", "null");
        return new() { Method = method, Mode = mode, Service = service, Implementation = implementation, Kind = kind, Lifetime = lifetime, Key = key, Text = text, Location = location };
    }

    /// <summary>A ServiceDescriptor built in place, by its constructor or its static helpers, or a local initialised with one.</summary>
    private DiRegistrationCall? ReadDescriptor(IOperation value, string method, DiRegistrationMode mode, Location location, int depth = 0)
    {
        value = Unwrap(value);
        switch (value)
        {
            case ILocalReferenceOperation local when depth == 0:
                if (local.Local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is VariableDeclaratorSyntax { Initializer.Value: { } initial }
                    && initial.SyntaxTree == model.SyntaxTree && model.GetOperation(initial, cancellationToken) is { } initialised)
                    return ReadDescriptor(initialised, method, mode, location, depth + 1);
                break;
            case IObjectCreationOperation { Constructor: { } constructor } creation when constructor.ContainingType.Name == "ServiceDescriptor":
                return Classify(method, mode, null, [], creation.Arguments, location, keyed: constructor.Parameters.Any(parameter => parameter.Name == "serviceKey"));
            case IInvocationOperation invocation when invocation.TargetMethod.ContainingType.Name == "ServiceDescriptor" && Namespace(invocation.TargetMethod) == DependencyInjection:
                var name = invocation.TargetMethod.Name;
                string? lifetime = name.EndsWith("Singleton", StringComparison.Ordinal) ? "Singleton" : name.EndsWith("Scoped", StringComparison.Ordinal) ? "Scoped"
                    : name.EndsWith("Transient", StringComparison.Ordinal) ? "Transient" : null;
                return Classify(method, mode, lifetime, invocation.TargetMethod.TypeArguments, invocation.Arguments, location, keyed: name.Contains("Keyed", StringComparison.Ordinal));
        }
        return new() { Method = method, Kind = DiRegistrationKinds.Helper, Text = "adds a service descriptor the finder cannot read", Location = location, CoversSource = true };
    }

    private static IOperation Unwrap(IOperation value)
    {
        while (value is IConversionOperation conversion) value = conversion.Operand;
        return value;
    }

    private static ITypeSymbol? TypeOf(IOperation value) => Unwrap(value) is ITypeOfOperation typeOf ? typeOf.TypeOperand : null;

    private static string? LifetimeOf(IOperation value) => Unwrap(value).ConstantValue is { HasValue: true, Value: int lifetime }
        ? lifetime switch { 0 => "Singleton", 1 => "Scoped", 2 => "Transient", _ => null } : null;

    /// <summary>A key as written, with its type and value when it is a constant.</summary>
    public static DiRegistrationKeyInfo ReadKey(IOperation value)
    {
        var inner = Unwrap(value);
        var text = Snippet(inner.Syntax);
        if (inner is IMemberReferenceOperation { Member: { Name: "AnyKey", ContainingType.Name: "KeyedService" } }) return new(text, null, Any: true);
        if (!inner.ConstantValue.HasValue) return new(text, null);
        return new(text, KeyIdentity(inner.Type, inner.ConstantValue.Value));
    }

    public static string KeyIdentity(ITypeSymbol? type, object? value) => (type is null ? "null" : Key(type)) + ":" + (value?.ToString() ?? "null");

    /// <summary>A helper that is handed assemblies or types may register the solution's own types.</summary>
    private static bool MentionsTypes(IOperation operation) => operation.Descendants().Any(child =>
        child is ITypeOfOperation || child.Type is INamedTypeSymbol { Name: "Assembly" } assembly && Namespace(assembly) == "System.Reflection");

    public static string Snippet(SyntaxNode syntax)
    {
        var text = Regex.Replace(syntax.ToString(), @"\s+", " ");
        return text.Length > 80 ? text[..79] + "…" : text;
    }

    /// <summary>The method's body in the solution's source, when it has one there; null for a method of a referenced assembly.</summary>
    public static SyntaxNode? SourceBody(IMethodSymbol method)
    {
        foreach (var reference in method.OriginalDefinition.DeclaringSyntaxReferences)
        {
            var body = reference.GetSyntax();
            if (body is BaseMethodDeclarationSyntax { Body: not null } or BaseMethodDeclarationSyntax { ExpressionBody: not null }
                or LocalFunctionStatementSyntax { Body: not null } or LocalFunctionStatementSyntax { ExpressionBody: not null })
                return body;
        }
        return null;
    }

    private static int NamePosition(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.SpanStart,
        MemberBindingExpressionSyntax binding => binding.Name.SpanStart,
        var expression => expression.SpanStart,
    };

    private static Location NameLocation(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax access => Location.Create(invocation.SyntaxTree, TextSpan.FromBounds(access.Name.SpanStart, invocation.Span.End)),
        MemberBindingExpressionSyntax binding => Location.Create(invocation.SyntaxTree, TextSpan.FromBounds(binding.Name.SpanStart, invocation.Span.End)),
        _ => invocation.GetLocation(),
    };

    /// <summary>The method, local function, accessor or top-level statements a call runs in; lambdas belong to the method around them.</summary>
    private DiRegistrationUnit? UnitOf(SyntaxNode node)
    {
        SyntaxNode? owner = node.Ancestors().FirstOrDefault(ancestor => ancestor is LocalFunctionStatementSyntax or BaseMethodDeclarationSyntax or AccessorDeclarationSyntax
            or BasePropertyDeclarationSyntax or BaseFieldDeclarationSyntax or GlobalStatementSyntax);
        if (owner is GlobalStatementSyntax) owner = owner.Parent;
        if (owner is null) return null;
        var path = owner.SyntaxTree.FilePath;
        var id = (path, owner.SpanStart);
        if (Units.TryGetValue(id, out var unit)) return unit;
        Units[id] = unit = new(path, owner.SpanStart, NameOf(owner), project);
        return unit;
    }

    private static string NameOf(SyntaxNode owner)
    {
        var type = owner.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText;
        string? member = owner switch
        {
            MethodDeclarationSyntax method => method.Identifier.ValueText,
            ConstructorDeclarationSyntax => "constructor",
            LocalFunctionStatementSyntax local => (owner.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText is { } outer ? outer + "." : "") + local.Identifier.ValueText,
            PropertyDeclarationSyntax property => property.Identifier.ValueText,
            AccessorDeclarationSyntax accessor => accessor.Ancestors().OfType<PropertyDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText,
            BaseFieldDeclarationSyntax field => field.Declaration.Variables.FirstOrDefault()?.Identifier.ValueText,
            CompilationUnitSyntax => null,
            _ => owner.Kind().ToString(),
        };
        if (owner is CompilationUnitSyntax) return Path.GetFileName(owner.SyntaxTree.FilePath) + " (top-level statements)";
        return type is null ? member ?? "" : member is null ? type : type + "." + member;
    }
}
