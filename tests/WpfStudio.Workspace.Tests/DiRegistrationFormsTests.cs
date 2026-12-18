using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Every way of registering a service that the finder reads, and the calls it must not take for one.</summary>
public sealed class DiRegistrationFormsTests
{
    internal const string Types = """
        public interface IFoo { }
        public sealed class Foo : IFoo { }
        public sealed class OtherFoo : IFoo { }
        public interface IRepository<T> { }
        public sealed class Repository<T> : IRepository<T> { }
        public interface IPayment { }
        public sealed class CardPayment : IPayment { }
        public enum PaymentKind { Card, Cash }

        """;

    internal static string Wiring(string body, string extra = "") => Types + extra + $$"""
        public static class Composition
        {
            public static void Configure(IServiceCollection services)
            {
                {{body}}
            }
        }
        """;

    internal static async Task<DiRegistrationReport> FindAsync(params string[] sources)
    {
        using var fixture = DiRegistrationFixture.Create(sources);
        return await fixture.FindAsync();
    }

    private static async Task<DiRegistrationEntry> SingleAsync(string body, string extra = "")
    {
        var report = await FindAsync(Wiring(body, extra));
        Assert.True(report.Available, report.Status);
        return Assert.Single(report.Registrations);
    }

    [Fact]
    public async Task GenericServiceAndImplementationIsATypeRegistrationWithItsLine()
    {
        var source = Wiring("services.AddSingleton<IFoo, Foo>();");
        var row = Assert.Single((await FindAsync(source)).Registrations);
        Assert.Equal(("IFoo", "Foo", DiRegistrationKinds.Type, "Singleton", "AddSingleton", DiRegistrationRoles.Only),
            (row.Service, row.Implementation, row.ImplementationKind, row.Lifetime, row.Method, row.Role));
        Assert.Equal("IFoo", row.ServiceKey);
        Assert.Equal(DiRegistrationFixture.PathOf("App", "Source0.cs"), row.Location.Path);
        Assert.Equal(DiRegistrationFixture.LineOf(source, "AddSingleton<IFoo, Foo>"), row.Location.Line);
        Assert.Equal("services.AddSingleton<IFoo, Foo>();", row.Location.LineText);
        Assert.Equal("Composition.Configure", row.Composition);
        Assert.Empty(row.Through);
        Assert.Equal(DiRegistrationFixture.PathOf("App", "Source0.cs"), row.ImplementationLocation?.Path);
    }

    [Fact]
    public async Task OneTypeArgumentRegistersTheTypeAsItself()
    {
        var row = await SingleAsync("services.AddScoped<Foo>();");
        Assert.Equal(("Foo", "Foo", "Scoped", DiRegistrationKinds.Type), (row.Service, row.Implementation, row.Lifetime, row.ImplementationKind));
    }

    [Fact]
    public async Task TypeofFormReadsServiceAndImplementation()
    {
        var row = await SingleAsync("services.AddTransient(typeof(IFoo), typeof(Foo));");
        Assert.Equal(("IFoo", "Foo", "Transient", DiRegistrationKinds.Type), (row.Service, row.Implementation, row.Lifetime, row.ImplementationKind));
    }

    [Fact]
    public async Task SingleTypeofRegistersTheTypeAsItself()
    {
        var row = await SingleAsync("services.AddSingleton(typeof(Foo));");
        Assert.Equal(("Foo", "Foo"), (row.Service, row.Implementation));
    }

    [Fact]
    public async Task GenericFactoryIsAFactory()
    {
        var row = await SingleAsync("services.AddSingleton<IFoo>(provider => new Foo());");
        Assert.Equal(("IFoo", DiRegistrationKinds.Factory, "Singleton"), (row.Service, row.ImplementationKind, row.Lifetime));
        Assert.Equal("factory: provider => new Foo()", row.Implementation);
        Assert.Empty(row.Parameters);
    }

    [Fact]
    public async Task TypeofFactoryIsAFactory()
    {
        var row = await SingleAsync("services.AddScoped(typeof(IFoo), provider => new Foo());");
        Assert.Equal(("IFoo", DiRegistrationKinds.Factory, "Scoped"), (row.Service, row.ImplementationKind, row.Lifetime));
    }

    [Fact]
    public async Task GenericInstanceIsASingletonInstance()
    {
        var row = await SingleAsync("services.AddSingleton<IFoo>(new Foo());");
        Assert.Equal(("IFoo", DiRegistrationKinds.Instance, "Singleton", "Foo"), (row.Service, row.ImplementationKind, row.Lifetime, row.ImplementationKey));
        Assert.Equal("instance: new Foo()", row.Implementation);
    }

    [Fact]
    public async Task TypeofInstanceIsAnInstance()
    {
        var row = await SingleAsync("services.AddSingleton(typeof(IFoo), new Foo());");
        Assert.Equal(("IFoo", DiRegistrationKinds.Instance), (row.Service, row.ImplementationKind));
    }

    [Fact]
    public async Task OpenGenericsAreShownOpen()
    {
        var row = await SingleAsync("services.AddScoped(typeof(IRepository<>), typeof(Repository<>));");
        Assert.Equal(("IRepository<>", "Repository<>", DiRegistrationKinds.OpenGeneric, "Scoped"), (row.Service, row.Implementation, row.ImplementationKind, row.Lifetime));
        Assert.Equal("IRepository<T>", row.ServiceKey);
    }

    [Fact]
    public async Task KeyedServicesCarryTheirKeyAsWritten()
    {
        var row = await SingleAsync("services.AddKeyedSingleton<IPayment, CardPayment>(\"card\");");
        Assert.Equal(("IPayment", "CardPayment", "\"card\"", "AddKeyedSingleton"), (row.Service, row.Implementation, row.Key, row.Method));
    }

    [Fact]
    public async Task EnumKeysAreKeys()
    {
        var row = await SingleAsync("services.AddKeyedScoped(typeof(IPayment), PaymentKind.Card, typeof(CardPayment));");
        Assert.Equal(("IPayment", "CardPayment", "PaymentKind.Card", "Scoped"), (row.Service, row.Implementation, row.Key, row.Lifetime));
    }

    [Fact]
    public async Task ServiceDescriptorConstructorPassedToAdd()
    {
        var row = await SingleAsync("services.Add(new ServiceDescriptor(typeof(IFoo), typeof(Foo), ServiceLifetime.Scoped));");
        Assert.Equal(("IFoo", "Foo", "Scoped", "Add", DiRegistrationKinds.Type), (row.Service, row.Implementation, row.Lifetime, row.Method, row.ImplementationKind));
    }

    [Fact]
    public async Task ServiceDescriptorHelpersPassedToAddAndTryAdd()
    {
        var report = await FindAsync(Wiring("""
            services.Add(ServiceDescriptor.Singleton<IFoo, Foo>());
            services.TryAdd(ServiceDescriptor.Scoped(typeof(IPayment), typeof(CardPayment)));
            services.Add(ServiceDescriptor.Describe(typeof(Foo), typeof(Foo), ServiceLifetime.Transient));
            """));
        Assert.Equal([("Foo", "Transient", "Add"), ("IFoo", "Singleton", "Add"), ("IPayment", "Scoped", "TryAdd")],
            report.Registrations.Select(row => (row.Service, row.Lifetime, row.Method)));
    }

    [Fact]
    public async Task ADescriptorInALocalIsRead()
    {
        var row = await SingleAsync("""
            var descriptor = new ServiceDescriptor(typeof(IFoo), typeof(Foo), ServiceLifetime.Transient);
            services.Add(descriptor);
            """);
        Assert.Equal(("IFoo", "Foo", "Transient"), (row.Service, row.Implementation, row.Lifetime));
    }

    [Fact]
    public async Task ADescriptorFromElsewhereCannotBeReadAndSaysSo()
    {
        var report = await FindAsync(Wiring("services.Add(Descriptors.Make());", "public static class Descriptors { public static ServiceDescriptor Make() => null!; }\n"));
        var row = Assert.Single(report.Registrations);
        Assert.Equal((DiRegistrationKinds.Helper, DiRegistrationRoles.Unknown, ""), (row.ImplementationKind, row.Role, row.Service));
        Assert.Contains("cannot read", row.Implementation);
    }

    [Fact]
    public async Task HostedServicesAreSingletonsOfIHostedServiceAddedOnce()
    {
        var report = await FindAsync(Wiring("""
            services.AddHostedService<Worker>();
            services.AddHostedService<Worker>();
            """, "public sealed class Worker : Microsoft.Extensions.Hosting.IHostedService { }\n"));
        Assert.Equal([("IHostedService", "Worker", "Singleton", DiRegistrationRoles.Only), ("IHostedService", "Worker", "Singleton", DiRegistrationRoles.Ignored)],
            report.Registrations.Select(row => (row.Service, row.Implementation, row.Lifetime, row.Role)));
    }

    [Fact]
    public async Task TypedHttpClientsAreTransientAndGetTheirHttpClient()
    {
        var report = await FindAsync(Wiring("""
            services.AddHttpClient();
            services.AddHttpClient<IApi, Api>();
            """, "public interface IApi { }\npublic sealed class Api(System.Net.Http.HttpClient http) : IApi { }\n"));
        var row = Assert.Single(report.Registrations);
        Assert.Equal(("IApi", "Api", "Transient"), (row.Service, row.Implementation, row.Lifetime));
        var parameter = Assert.Single(row.Parameters);
        Assert.Equal(("http", DiRegistrationStatuses.Supplied), (parameter.Name, parameter.Status));
        Assert.DoesNotContain(report.Problems, problem => problem.Kind == DiRegistrationProblemKinds.NotRegistered);
    }

    [Fact]
    public async Task DbContextsAreScopedUnlessToldOtherwiseAndGetTheirOptions()
    {
        var report = await FindAsync(Wiring("""
            services.AddDbContext<ShopDb>();
            services.AddDbContext<AuditDb>(contextLifetime: ServiceLifetime.Transient);
            """, """
            public sealed class ShopDb(Microsoft.EntityFrameworkCore.DbContextOptions<ShopDb> options) : Microsoft.EntityFrameworkCore.DbContext { }
            public sealed class AuditDb : Microsoft.EntityFrameworkCore.DbContext { }

            """));
        Assert.Equal([("AuditDb", "Transient"), ("ShopDb", "Scoped")], report.Registrations.Select(row => (row.Service, row.Lifetime)));
        Assert.Equal(DiRegistrationStatuses.Supplied, Assert.Single(report.Registrations[1].Parameters).Status);
    }

    [Fact]
    public async Task RegistrationsInsideAHostBuilderLambdaAreFound()
    {
        var report = await FindAsync(Types + """
            public sealed class Uses(Microsoft.Extensions.Hosting.IHostEnvironment environment) { }
            public static class Program
            {
                public static void Main() => Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
                    .ConfigureServices((context, services) => services.AddSingleton<Uses>());
            }
            """);
        var row = Assert.Single(report.Registrations);
        Assert.Equal(("Uses", "Program.Main"), (row.Service, row.Composition));
        Assert.Equal(DiRegistrationStatuses.Supplied, Assert.Single(row.Parameters).Status);
    }

    [Fact]
    public async Task TopLevelStatementsWithANewServiceCollection()
    {
        using var fixture = DiRegistrationFixture.Create(new DiProject("App", [], [("Program.cs", """
            var services = new ServiceCollection();
            services.AddSingleton<IFoo, Foo>();
            public interface IFoo { }
            public sealed class Foo : IFoo { }
            """)]));
        var row = Assert.Single((await fixture.FindAsync()).Registrations);
        Assert.Equal(("IFoo", "Program.cs (top-level statements)"), (row.Service, row.Composition));
    }

    [Fact]
    public async Task CommunityToolkitIocBuildsOnTheSameCollection()
    {
        var report = await FindAsync(Types + """
            public static class App
            {
                public static void Start()
                {
                    CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.ConfigureServices(new ServiceCollection().AddSingleton<IFoo, Foo>().BuildServiceProvider());
                    var foo = CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetRequiredService<IFoo>();
                }
            }
            """);
        Assert.Equal("IFoo", Assert.Single(report.Registrations).Service);
        Assert.Contains(report.Uses, use => use.ServiceKey == "IFoo" && use.Kind == DiRegistrationUseKinds.GetRequiredService);
    }

    [Fact]
    public async Task AMethodMerelyNamedAddSingletonIsNotARegistration()
    {
        var report = await FindAsync(Types + """
            public sealed class Registry { public void AddSingleton<T>() { } }
            public static class Composition { public static void Configure(Registry registry) => registry.AddSingleton<Foo>(); }
            """);
        Assert.True(report.Available);
        Assert.Empty(report.Registrations);
        Assert.Contains(report.Limits, limit => limit.StartsWith("No call that registers a service was found", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChainedCallsKeepTheirOrder()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IFoo, Foo>().AddSingleton<IFoo, OtherFoo>();"));
        Assert.Equal([("Foo", 1, DiRegistrationRoles.Enumerable), ("OtherFoo", 2, DiRegistrationRoles.Wins)],
            report.Registrations.Select(row => (row.Implementation, row.Order, row.Role)));
    }

    [Fact]
    public async Task TheProjectsOfTheSolutionAreListed()
    {
        using var fixture = DiRegistrationFixture.Create(new DiProject("Core", [], [("A.cs", "public sealed class A { }")]),
            new DiProject("App", ["Core"], [("B.cs", "public sealed class B { }")]));
        var report = await fixture.FindAsync();
        Assert.Equal(["Core", "App"], report.Projects.Select(project => project.Name));
        Assert.Equal(DiRegistrationFixture.PathOf("App", "App.csproj"), report.Projects[1].ProjectPath);
    }

    [Fact]
    public async Task CancellationStopsTheSearch()
    {
        using var fixture = DiRegistrationFixture.Create(Wiring("services.AddSingleton<IFoo, Foo>();"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.FindAsync(cancelled.Token));
    }

    [Fact]
    public async Task AnOldWorkerAsksForARestart()
    {
        var proxy = System.Reflection.DispatchProxy.Create<IWorkspaceRpc, MissingMethodProxy>();
        var report = await DiRegistrationWorker.AskAsync(proxy, new(), CancellationToken.None);
        Assert.False(report.Available);
        Assert.Equal("This language worker cannot list service registrations. Restart the language service.", report.Status);
    }

    public class MissingMethodProxy : System.Reflection.DispatchProxy
    {
        // The exception's constructors are not public: the worker's connection makes it from the remote error.
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            throw (StreamJsonRpc.RemoteMethodNotFoundException)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(StreamJsonRpc.RemoteMethodNotFoundException));
    }
}
