using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// In-memory solutions for the service-registration finder. The dependency-injection, hosting, logging, options, HTTP, Entity
/// Framework types it recognises are compiled here from minimal stand-ins with the real namespaces, names and
/// parameter names, into an assembly the projects reference, because the finder must see them as metadata, not as source to follow.
/// CommunityToolkit.Mvvm's real Ioc is already among the test's references.
/// </summary>
internal sealed class DiRegistrationFixture : IDisposable
{
    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static readonly Lazy<MetadataReference> Framework = new(CompileFramework);
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "WpfStudio.DiFixture");

    /// <summary>What every test file starts with.</summary>
    public const string Usings = """
        using System;
        using System.Collections.Generic;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.DependencyInjection.Extensions;

        """;

    private DiRegistrationFixture(AdhocWorkspace workspace) => Workspace = workspace;
    public AdhocWorkspace Workspace { get; }

    /// <summary>One project, App, with these files (Source0.cs, Source1.cs, …), each with <see cref="Usings"/> in front.</summary>
    public static DiRegistrationFixture Create(params string[] sources) =>
        Create(new DiProject("App", [], [.. sources.Select((source, i) => ($"Source{i}.cs", source))]));

    public static DiRegistrationFixture Create(params DiProject[] projects)
    {
        var workspace = new AdhocWorkspace();
        var ids = projects.ToDictionary(project => project.Name, _ => ProjectId.CreateNewId());
        foreach (var project in projects)
        {
            var folder = Path.Combine(Root, project.Name);
            var info = ProjectInfo.Create(ids[project.Name], VersionStamp.Create(), project.Name, project.Name, LanguageNames.CSharp,
                filePath: Path.Combine(folder, project.Name + ".csproj"),
                parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
                compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
                metadataReferences: [.. PlatformReferences, Framework.Value],
                projectReferences: project.References.Select(reference => new ProjectReference(ids[reference])));
            workspace.AddProject(info);
            foreach (var (file, text) in project.Sources)
            {
                var path = Path.Combine(folder, file);
                workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(ids[project.Name]), file,
                    loader: TextLoader.From(TextAndVersion.Create(SourceText.From(Usings + text), VersionStamp.Create(), path)), filePath: path));
            }
        }
        return new(workspace);
    }

    public static string PathOf(string project, string file) => Path.Combine(Root, project, file);

    public Task<DiRegistrationReport> FindAsync(CancellationToken cancellationToken = default) =>
        DiRegistrationFinder.FindAsync(Workspace.CurrentSolution, new(), cancellationToken);

    /// <summary>The line in a fixture file (1-based, counting the usings in front) of the first line that contains <paramref name="text"/>.</summary>
    public static int LineOf(string source, string text)
    {
        var lines = (Usings + source).Split('\n');
        for (int i = 0; i < lines.Length; i++) if (lines[i].Contains(text, StringComparison.Ordinal)) return i + 1;
        throw new InvalidOperationException($"'{text}' is not in the source.");
    }

    public void Dispose() => Workspace.Dispose();

    private static MetadataReference CompileFramework()
    {
        var tree = CSharpSyntaxTree.ParseText(FrameworkSource(), new CSharpParseOptions(LanguageVersion.Preview));
        var compilation = CSharpCompilation.Create("DiStandIns", [tree], PlatformReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        if (!emitted.Success)
            throw new InvalidOperationException("The stand-in framework does not compile: " + string.Join("; ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    private static string FrameworkSource()
    {
        var core = new StringBuilder();
        var tries = new StringBuilder();
        foreach (var lifetime in new[] { "Singleton", "Scoped", "Transient" })
        {
            core.Append($$"""
                    public static IServiceCollection Add{{lifetime}}(this IServiceCollection services, Type serviceType, Type implementationType) => services;
                    public static IServiceCollection Add{{lifetime}}(this IServiceCollection services, Type serviceType, Func<IServiceProvider, object> implementationFactory) => services;
                    public static IServiceCollection Add{{lifetime}}<TService, TImplementation>(this IServiceCollection services) where TService : class where TImplementation : class, TService => services;
                    public static IServiceCollection Add{{lifetime}}(this IServiceCollection services, Type serviceType) => services;
                    public static IServiceCollection Add{{lifetime}}<TService>(this IServiceCollection services) where TService : class => services;
                    public static IServiceCollection Add{{lifetime}}<TService>(this IServiceCollection services, Func<IServiceProvider, TService> implementationFactory) where TService : class => services;
                    public static IServiceCollection Add{{lifetime}}<TService, TImplementation>(this IServiceCollection services, Func<IServiceProvider, TImplementation> implementationFactory) where TService : class where TImplementation : class, TService => services;
                    public static IServiceCollection AddKeyed{{lifetime}}<TService, TImplementation>(this IServiceCollection services, object? serviceKey) where TService : class where TImplementation : class, TService => services;
                    public static IServiceCollection AddKeyed{{lifetime}}<TService>(this IServiceCollection services, object? serviceKey, Func<IServiceProvider, object?, TService> implementationFactory) where TService : class => services;
                    public static IServiceCollection AddKeyed{{lifetime}}(this IServiceCollection services, Type serviceType, object? serviceKey, Type implementationType) => services;

                """);
            tries.Append($$"""
                    public static void TryAdd{{lifetime}}(this IServiceCollection collection, Type service) { }
                    public static void TryAdd{{lifetime}}(this IServiceCollection collection, Type service, Type implementationType) { }
                    public static void TryAdd{{lifetime}}<TService>(this IServiceCollection collection) where TService : class { }
                    public static void TryAdd{{lifetime}}<TService, TImplementation>(this IServiceCollection collection) where TService : class where TImplementation : class, TService { }
                    public static void TryAdd{{lifetime}}<TService>(this IServiceCollection services, Func<IServiceProvider, TService> implementationFactory) where TService : class { }
                    public static void TryAddKeyed{{lifetime}}<TService, TImplementation>(this IServiceCollection collection, object? serviceKey) where TService : class where TImplementation : class, TService { }

                """);
        }
        return $$"""
            using System;
            using System.Collections.Generic;

            namespace Microsoft.Extensions.DependencyInjection
            {
                public enum ServiceLifetime { Singleton, Scoped, Transient }
                public interface IServiceCollection : IList<ServiceDescriptor> { }
                public class ServiceCollection : List<ServiceDescriptor>, IServiceCollection { }
                public interface IServiceScopeFactory { }
                public interface IHttpClientBuilder { }
                public sealed class FromKeyedServicesAttribute(object? key) : Attribute { public object? Key { get; } = key; }
                public sealed class ServiceKeyAttribute : Attribute { }
                public static class KeyedService { public static object AnyKey { get; } = new(); }
                public class ServiceDescriptor
                {
                    public ServiceDescriptor(Type serviceType, Type implementationType, ServiceLifetime lifetime) { }
                    public ServiceDescriptor(Type serviceType, object instance) { }
                    public ServiceDescriptor(Type serviceType, Func<IServiceProvider, object> factory, ServiceLifetime lifetime) { }
                    public ServiceDescriptor(Type serviceType, object? serviceKey, Type implementationType, ServiceLifetime lifetime) { }
                    public static ServiceDescriptor Singleton<TService, TImplementation>() where TService : class where TImplementation : class, TService => null!;
                    public static ServiceDescriptor Scoped(Type service, Type implementationType) => null!;
                    public static ServiceDescriptor Transient<TService, TImplementation>() where TService : class where TImplementation : class, TService => null!;
                    public static ServiceDescriptor Transient<TService>(Func<IServiceProvider, TService> implementationFactory) where TService : class => null!;
                    public static ServiceDescriptor Describe(Type serviceType, Type implementationType, ServiceLifetime lifetime) => null!;
                    public static ServiceDescriptor KeyedSingleton<TService, TImplementation>(object? serviceKey) where TService : class where TImplementation : class, TService => null!;
                }
                public static class ServiceCollectionServiceExtensions
                {
            {{core}}
                    public static IServiceCollection AddSingleton(this IServiceCollection services, Type serviceType, object implementationInstance) => services;
                    public static IServiceCollection AddSingleton<TService>(this IServiceCollection services, TService implementationInstance) where TService : class => services;
                }
                public static class ServiceProviderServiceExtensions
                {
                    public static T? GetService<T>(this IServiceProvider provider) => default;
                    public static T GetRequiredService<T>(this IServiceProvider provider) where T : notnull => default!;
                    public static object GetRequiredService(this IServiceProvider provider, Type serviceType) => null!;
                    public static IEnumerable<T> GetServices<T>(this IServiceProvider provider) => [];
                }
                public static class ServiceProviderKeyedServiceExtensions
                {
                    public static T? GetKeyedService<T>(this IServiceProvider provider, object? serviceKey) => default;
                    public static T GetRequiredKeyedService<T>(this IServiceProvider provider, object? serviceKey) where T : notnull => default!;
                }
                public static class ServiceCollectionContainerBuilderExtensions
                {
                    public static IServiceProvider BuildServiceProvider(this IServiceCollection services) => null!;
                }
                public static class ServiceCollectionHostedServiceExtensions
                {
                    public static IServiceCollection AddHostedService<THostedService>(this IServiceCollection services) where THostedService : class, Microsoft.Extensions.Hosting.IHostedService => services;
                }
                public static class HttpClientFactoryServiceCollectionExtensions
                {
                    public static IServiceCollection AddHttpClient(this IServiceCollection services) => services;
                    public static IHttpClientBuilder AddHttpClient<TClient>(this IServiceCollection services) where TClient : class => null!;
                    public static IHttpClientBuilder AddHttpClient<TClient, TImplementation>(this IServiceCollection services) where TClient : class where TImplementation : class, TClient => null!;
                }
                public static class EntityFrameworkServiceCollectionExtensions
                {
                    public static IServiceCollection AddDbContext<TContext>(this IServiceCollection serviceCollection, Action<Microsoft.EntityFrameworkCore.DbContextOptionsBuilder>? optionsAction = null,
                        ServiceLifetime contextLifetime = ServiceLifetime.Scoped, ServiceLifetime optionsLifetime = ServiceLifetime.Scoped) where TContext : Microsoft.EntityFrameworkCore.DbContext => serviceCollection;
                }
                public static class OptionsServiceCollectionExtensions
                {
                    public static IServiceCollection AddOptions(this IServiceCollection services) => services;
                    public static IServiceCollection Configure<TOptions>(this IServiceCollection services, Action<TOptions> configureOptions) where TOptions : class => services;
                }
                public static class MemoryCacheServiceCollectionExtensions
                {
                    public static IServiceCollection AddMemoryCache(this IServiceCollection services) => services;
                    public static IServiceCollection AddDistributedMemoryCache(this IServiceCollection services) => services;
                }
                public static class LoggingServiceCollectionExtensions
                {
                    public static IServiceCollection AddLogging(this IServiceCollection services) => services;
                }
                public static class ServiceCollectionExtensions
                {
                    public static IServiceCollection Scan(this IServiceCollection services, Action<object> action) => services;
                }
            }
            namespace Microsoft.Extensions.DependencyInjection.Extensions
            {
                public static class ServiceCollectionDescriptorExtensions
                {
                    public static IServiceCollection Add(this IServiceCollection collection, ServiceDescriptor descriptor) => collection;
                    public static void TryAdd(this IServiceCollection collection, ServiceDescriptor descriptor) { }
                    public static void TryAddEnumerable(this IServiceCollection services, ServiceDescriptor descriptor) { }
                    public static void TryAddEnumerable(this IServiceCollection services, IEnumerable<ServiceDescriptor> descriptors) { }
                    public static IServiceCollection Replace(this IServiceCollection collection, ServiceDescriptor descriptor) => collection;
                    public static IServiceCollection RemoveAll<T>(this IServiceCollection collection) => collection;
                    public static IServiceCollection RemoveAll(this IServiceCollection collection, Type serviceType) => collection;
                    public static void TryAddSingleton<TService>(this IServiceCollection collection, TService instance) where TService : class { }
            {{tries}}
                }
            }
            namespace Microsoft.Extensions.Hosting
            {
                public interface IHostedService { }
                public interface IHostEnvironment { }
                public interface IHostBuilder { IHostBuilder ConfigureServices(Action<object, Microsoft.Extensions.DependencyInjection.IServiceCollection> configureDelegate); }
                public static class Host { public static IHostBuilder CreateDefaultBuilder() => null!; }
            }
            namespace Microsoft.Extensions.Caching.Memory
            {
                public interface IMemoryCache { }
            }
            namespace Microsoft.Extensions.Caching.Distributed
            {
                public interface IDistributedCache { }
            }
            namespace Microsoft.Extensions.Hosting.Internal
            {
                public interface IUnknownToTheFinder { }
            }
            namespace Microsoft.Extensions.Logging
            {
                public interface ILogger { }
                public interface ILogger<out TCategoryName> : ILogger { }
                public interface ILoggerFactory { }
            }
            namespace Microsoft.Extensions.Options
            {
                public interface IOptions<out TOptions> where TOptions : class { }
            }
            namespace Microsoft.EntityFrameworkCore
            {
                public class DbContext { }
                public class DbContextOptions { }
                public class DbContextOptions<TContext> : DbContextOptions where TContext : DbContext { }
                public class DbContextOptionsBuilder { }
            }
            namespace ThirdParty
            {
                public interface IThirdPartyClock { }
                public static class ThirdPartyExtensions
                {
                    public static Microsoft.Extensions.DependencyInjection.IServiceCollection AddThirdParty(this Microsoft.Extensions.DependencyInjection.IServiceCollection services) => services;
                    public static Microsoft.Extensions.DependencyInjection.IServiceCollection AddFromAssembly(this Microsoft.Extensions.DependencyInjection.IServiceCollection services, System.Reflection.Assembly assembly) => services;
                }
            }
            """;
    }
}

internal sealed record DiProject(string Name, string[] References, (string File, string Text)[] Sources);
