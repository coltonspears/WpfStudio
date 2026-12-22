using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>How the service-registration finder names, compares and substitutes types, and recognises the container's own ones.</summary>
internal static class DiRegistrationTypes
{
    public const string DependencyInjection = "Microsoft.Extensions.DependencyInjection";

    // The identity of a type: namespaces and containing types, so two IOrderService of different namespaces are different services.
    private static readonly SymbolDisplayFormat KeyFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private static readonly SymbolDisplayFormat ShortFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    /// <summary>An open generic such as <c>typeof(IRepository&lt;&gt;)</c>.</summary>
    public static bool IsOpen(ITypeSymbol? type) => type is INamedTypeSymbol { IsUnboundGenericType: true };

    /// <summary>The identity of a type. An open generic has the identity of its definition, <c>Shop.IRepository&lt;T&gt;</c>.</summary>
    public static string Key(ITypeSymbol type) => type is INamedTypeSymbol { IsUnboundGenericType: true } open ? DefinitionKey(open) : type.ToDisplayString(KeyFormat);

    /// <summary>The identity of a generic type's definition, which every constructed form of it shares.</summary>
    public static string DefinitionKey(INamedTypeSymbol type) => type.OriginalDefinition.ToDisplayString(KeyFormat);

    /// <summary>The type as C# code names it, without its namespace; an open generic as <c>IRepository&lt;&gt;</c>.</summary>
    public static string Display(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { IsUnboundGenericType: true } open) return type.ToDisplayString(ShortFormat);
        var definition = open.OriginalDefinition;
        var container = definition.ContainingType is { } outer ? Display(outer) + "." : "";
        return container + definition.Name + "<" + new string(',', definition.Arity - 1) + ">";
    }

    /// <summary>Puts the type arguments of a call to a generic helper in place of its method's type parameters.</summary>
    public static ITypeSymbol Substitute(ITypeSymbol type, ImmutableArray<ITypeSymbol> arguments)
    {
        if (arguments.IsDefaultOrEmpty) return type;
        switch (type)
        {
            case ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } parameter when parameter.Ordinal < arguments.Length:
                return arguments[parameter.Ordinal];
            case INamedTypeSymbol { IsGenericType: true, IsUnboundGenericType: false } named:
                var substituted = named.TypeArguments.Select(argument => Substitute(argument, arguments)).ToArray();
                if (substituted.SequenceEqual(named.TypeArguments, SymbolEqualityComparer.Default)) return type;
                try
                {
                    return named.ConstructedFrom.Construct(substituted);
                }
                catch (ArgumentException)
                {
                    return type;
                }
            default:
                return type;
        }
    }

    public static bool ContainsTypeParameter(ITypeSymbol? type) => type switch
    {
        ITypeParameterSymbol => true,
        INamedTypeSymbol { IsUnboundGenericType: true } => false,
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter),
        IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
        _ => false,
    };

    public static string Namespace(ISymbol symbol) => symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : "";

    /// <summary>True for <c>IServiceCollection</c> and anything that implements it, such as <c>ServiceCollection</c>.</summary>
    public static bool IsCollection(ITypeSymbol? type) =>
        type is not null && (IsServiceCollection(type) || type.AllInterfaces.Any(IsServiceCollection));

    private static bool IsServiceCollection(ITypeSymbol type) => type is INamedTypeSymbol { Name: "IServiceCollection" } && Namespace(type) == DependencyInjection;

    public static bool IsSystemType(ITypeSymbol? type) => type is INamedTypeSymbol { Name: "Type" } && Namespace(type) == "System";

    public static bool IsNamed(ITypeSymbol? type, string ns, string name) => type is INamedTypeSymbol named && named.Name == name && Namespace(named) == ns;

    /// <summary>Declared in the solution's own code, as opposed to a referenced assembly.</summary>
    public static bool InSource(ITypeSymbol type) => type.OriginalDefinition.Locations.Any(location => location.IsInSource);

    /// <summary>What a type parameter's element is when the container builds a list of it: <c>IEnumerable&lt;T&gt;</c>.</summary>
    public static ITypeSymbol? EnumerableElement(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "IEnumerable", Arity: 1 } named && Namespace(named) == "System.Collections.Generic" ? named.TypeArguments[0] : null;

    /// <summary>The services every container gives without registration.</summary>
    public static bool IsContainerService(ITypeSymbol type) =>
        IsNamed(type, "System", "IServiceProvider")
        || type is INamedTypeSymbol { Name: "IServiceScopeFactory" or "IServiceProviderIsService" or "IServiceProviderIsKeyedService" or "IKeyedServiceProvider" } named
            && Namespace(named) == DependencyInjection;

    public static bool IsLogging(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "ILogger", Arity: 1 } or INamedTypeSymbol { Name: "ILoggerFactory", Arity: 0 } && Namespace(type) == "Microsoft.Extensions.Logging";

    public static bool IsOptions(ITypeSymbol type) =>
        type is INamedTypeSymbol { Arity: 1, Name: "IOptions" or "IOptionsSnapshot" or "IOptionsMonitor" or "IOptionsFactory" or "IOptionsMonitorCache" }
        && Namespace(type) == "Microsoft.Extensions.Options";

    /// <summary>Types of the hosting and web frameworks. A host registers some of them; the ones it does not are not all known.</summary>
    public static bool IsFrameworkType(ITypeSymbol type)
    {
        var ns = Namespace(type);
        return ns.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) || ns.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal);
    }

    /// <summary>
    /// What every generic host registers itself (Host.CreateDefaultBuilder, Host.CreateApplicationBuilder, new HostBuilder()), besides
    /// logging, options and the container's own services, which are recognised apart.
    /// </summary>
    private static readonly HashSet<string> HostServices = new(StringComparer.Ordinal)
    {
        "Microsoft.Extensions.Hosting.IHost", "Microsoft.Extensions.Hosting.IHostEnvironment", "Microsoft.Extensions.Hosting.IHostingEnvironment",
        "Microsoft.Extensions.Hosting.IHostApplicationLifetime", "Microsoft.Extensions.Hosting.IApplicationLifetime", "Microsoft.Extensions.Hosting.IHostLifetime",
        "Microsoft.Extensions.Hosting.HostBuilderContext", "Microsoft.Extensions.Configuration.IConfiguration", "System.Diagnostics.Metrics.IMeterFactory",
    };

    /// <summary>What a web host adds to those (WebApplication.CreateBuilder, WebHost, ConfigureWebHostDefaults).</summary>
    private static readonly HashSet<string> WebHostServices = new(StringComparer.Ordinal)
    {
        "Microsoft.AspNetCore.Hosting.IWebHostEnvironment", "Microsoft.AspNetCore.Hosting.IHostingEnvironment", "Microsoft.AspNetCore.Hosting.Server.IServer",
        "Microsoft.AspNetCore.Hosting.Builder.IApplicationBuilderFactory", "Microsoft.AspNetCore.Http.IHttpContextFactory", "Microsoft.AspNetCore.Routing.LinkGenerator",
        "Microsoft.Extensions.ObjectPool.ObjectPoolProvider", "System.Diagnostics.DiagnosticListener", "System.Diagnostics.DiagnosticSource",
    };

    /// <summary>True when the host registers <paramref name="type"/> without an Add… call; <paramref name="web"/> for a web host.</summary>
    public static bool IsHostService(ITypeSymbol type, bool web) => HostServices.Contains(Key(type)) || web && WebHostServices.Contains(Key(type));

    /// <summary>Framework services no host registers: each needs its own Add… call (see <see cref="SuppliedBy"/>), named here for the message.</summary>
    public static readonly IReadOnlyDictionary<string, string> NeedsCall = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Microsoft.Extensions.Caching.Memory.IMemoryCache"] = "AddMemoryCache",
        ["Microsoft.Extensions.Caching.Distributed.IDistributedCache"] = "AddDistributedMemoryCache, AddStackExchangeRedisCache or another distributed cache",
        ["Microsoft.Extensions.Caching.Hybrid.HybridCache"] = "AddHybridCache",
        ["Microsoft.AspNetCore.Http.IHttpContextAccessor"] = "AddHttpContextAccessor",
        ["System.Net.Http.IHttpClientFactory"] = "AddHttpClient",
    };

    /// <summary>The services a framework Add… call registers that the finder does not list as rows.</summary>
    public static IReadOnlyList<string> SuppliedBy(string method) => method switch
    {
        "AddMemoryCache" => ["Microsoft.Extensions.Caching.Memory.IMemoryCache"],
        "AddDistributedMemoryCache" or "AddStackExchangeRedisCache" or "AddDistributedSqlServerCache" or "AddCosmosCache" or "AddDistributedRedisCache"
            => ["Microsoft.Extensions.Caching.Distributed.IDistributedCache"],
        "AddHybridCache" => ["Microsoft.Extensions.Caching.Hybrid.HybridCache"],
        "AddHttpContextAccessor" => ["Microsoft.AspNetCore.Http.IHttpContextAccessor"],
        _ => [],
    };

    /// <summary>A source location with its line of code, for links in the list.</summary>
    public static SourceLocation ToSource(Location location, string? display = null, string? projectPath = null, string? projectName = null)
    {
        var tree = location.SourceTree!;
        var span = location.GetLineSpan();
        var text = tree.GetText();
        int line = Math.Clamp(span.StartLinePosition.Line, 0, Math.Max(0, text.Lines.Count - 1));
        var lineText = text.Lines.Count == 0 ? "" : text.Lines[line].ToString().Trim();
        if (lineText.Length > 240) lineText = lineText[..240] + "…";
        return new(tree.FilePath, location.SourceSpan.Start, location.SourceSpan.Length, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1,
            display, ProjectPath: projectPath, ProjectName: projectName, LineText: lineText);
    }
}
