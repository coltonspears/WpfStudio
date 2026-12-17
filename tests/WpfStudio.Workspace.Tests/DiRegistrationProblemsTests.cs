using WpfStudio.Contracts;
using static WpfStudio.Workspace.Tests.DiRegistrationFormsTests;

namespace WpfStudio.Workspace.Tests;

/// <summary>Each kind of problem, with a case that must be reported and a neighbouring one that must not.</summary>
public sealed class DiRegistrationProblemsTests
{
    private static IEnumerable<DiRegistrationProblem> Of(DiRegistrationReport report, string kind) => report.Problems.Where(problem => problem.Kind == kind);

    private static DiRegistrationParameter Parameter(DiRegistrationReport report, string implementation, string name) =>
        report.Registrations.First(row => row.Implementation == implementation).Parameters.Single(parameter => parameter.Name == name);

    // ------------------------------------------------------------------ Not registered

    [Fact]
    public async Task AConstructorParameterNothingRegistersIsReportedAtBothEnds()
    {
        const string extra = """
            public interface IClock { }
            public sealed class Orders(IClock clock) { }

            """;
        var source = Wiring("services.AddSingleton<Orders>();", extra);
        var report = await FindAsync(source);
        var problem = Assert.Single(Of(report, DiRegistrationProblemKinds.NotRegistered));
        Assert.Equal("Orders takes IClock clock, and nothing registers IClock. Resolving Orders fails.", problem.Message);
        Assert.Equal(DiRegistrationFixture.LineOf(source, "Orders(IClock clock)"), problem.Location.Line);
        Assert.Equal(DiRegistrationFixture.LineOf(source, "AddSingleton<Orders>"), problem.Other?.Line);
        Assert.Equal(DiRegistrationStatuses.NotRegistered, Parameter(report, "Orders", "clock").Status);
    }

    [Fact]
    public async Task ARegisteredParameterIsResolvedToItsRegistrationsWithTheWinnerLast()
    {
        var report = await FindAsync(Wiring("""
            services.AddSingleton<IClock, SystemClock>();
            services.AddSingleton<IClock, FakeClock>();
            services.AddSingleton<Orders>();
            """, """
            public interface IClock { }
            public sealed class SystemClock : IClock { }
            public sealed class FakeClock : IClock { }
            public sealed class Orders(IClock clock) { }

            """));
        Assert.DoesNotContain(report.Problems, problem => problem.Kind != DiRegistrationProblemKinds.Unused);
        var clock = Parameter(report, "Orders", "clock");
        Assert.Equal(DiRegistrationStatuses.Registered, clock.Status);
        Assert.Equal(["SystemClock", "FakeClock"], clock.Registrations.Select(id => report.Registrations[id].Implementation));
    }

    [Fact]
    public async Task WhatTheContainerSuppliesIsNotReported()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<Orders>();", """
            public sealed class Orders(IServiceProvider provider, IServiceScopeFactory scopes) { }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
        Assert.All(report.Registrations[0].Parameters, parameter => Assert.Equal(DiRegistrationStatuses.Supplied, parameter.Status));
    }

    [Fact]
    public async Task AParameterWithADefaultValueIsOptional()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<Orders>();", """
            public interface IClock { }
            public sealed class Orders(IClock? clock = null) { }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
        Assert.Equal(DiRegistrationStatuses.Optional, Parameter(report, "Orders", "clock").Status);
    }

    [Fact]
    public async Task AListOfServicesIsNeverMissing()
    {
        var report = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.AddSingleton<IFoo, OtherFoo>();
            services.AddSingleton<Orders>();
            """, """
            public interface IPlugin { }
            public sealed class Orders(IEnumerable<IFoo> foos, IEnumerable<IPlugin> plugins) { }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
        var foos = Parameter(report, "Orders", "foos");
        Assert.Equal((DiRegistrationStatuses.Registered, 2, true), (foos.Status, foos.Registrations.Count, foos.IsList));
        Assert.Equal(DiRegistrationStatuses.Supplied, Parameter(report, "Orders", "plugins").Status);
        Assert.True(Parameter(report, "Orders", "plugins").IsList);
        Assert.Equal("An empty list: nothing registers IPlugin.", Parameter(report, "Orders", "plugins").Note);
    }

    [Fact]
    public async Task AnOpenGenericRegistrationSuppliesItsClosedForms()
    {
        var report = await FindAsync(Wiring("""
            services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
            services.AddScoped<Orders>();
            """, "public sealed class Order { }\npublic sealed class Orders(IRepository<Order> orders) { }\n"));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
        var orders = Parameter(report, "Orders", "orders");
        Assert.Equal(DiRegistrationStatuses.Registered, orders.Status);
        Assert.Equal("Repository<>", report.Registrations[Assert.Single(orders.Registrations)].Implementation);
    }

    [Fact]
    public async Task OfSeveralConstructorsTheOneTheContainerCanUseCounts()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IFoo, Foo>(); services.AddSingleton<Orders>();", """
            public interface IClock { }
            public sealed class Orders
            {
                public Orders(IFoo foo) { }
                public Orders(IFoo foo, IClock clock) { }
            }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
        Assert.Equal(["foo"], report.Registrations.Single(row => row.Service == "Orders").Parameters.Select(parameter => parameter.Name));
    }

    [Fact]
    public async Task GetRequiredServiceOfAnUnregisteredTypeIsReportedAndGetServiceIsNot()
    {
        const string extra = """
            public interface IClock { }
            public sealed class Shell(IServiceProvider provider)
            {
                public void Start()
                {
                    var foo = provider.GetRequiredService<IFoo>();
                    var clock = provider.GetRequiredService<IClock>();
                    var maybe = provider.GetService<IClock>();
                }
            }

            """;
        var source = Wiring("services.AddSingleton<IFoo, Foo>(); services.AddSingleton<Shell>();", extra);
        var problem = Assert.Single(Of(await FindAsync(source), DiRegistrationProblemKinds.NotRegistered));
        Assert.Equal("provider.GetRequiredService<IClock>() throws: nothing registers IClock.", problem.Message);
        Assert.Equal(DiRegistrationFixture.LineOf(source, "GetRequiredService<IClock>"), problem.Location.Line);
        Assert.Equal(DiRegistrationFixture.LineOf(source, "public interface IClock"), problem.Other?.Line);
    }

    [Fact]
    public async Task GetRequiredServiceWithTypeofIsCheckedToo()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IFoo, Foo>();", """
            public interface IClock { }
            public static class Use { public static object Get(IServiceProvider provider) => provider.GetRequiredService(typeof(IClock)); }

            """));
        Assert.Equal("IClock", Assert.Single(Of(report, DiRegistrationProblemKinds.NotRegistered)).Service);
    }

    [Fact]
    public async Task KeyedParametersNeedTheirKey()
    {
        var report = await FindAsync(Wiring("""
            services.AddKeyedSingleton<IPayment, CardPayment>("card");
            services.AddSingleton<Checkout>();
            services.AddSingleton<Refunds>();
            """, """
            public sealed class Checkout([FromKeyedServices("card")] IPayment payment) { }
            public sealed class Refunds([FromKeyedServices("cash")] IPayment payment) { }

            """));
        Assert.Equal(DiRegistrationStatuses.Registered, Parameter(report, "Checkout", "payment").Status);
        Assert.Equal("\"card\"", Parameter(report, "Checkout", "payment").Key);
        var problem = Assert.Single(Of(report, DiRegistrationProblemKinds.NotRegistered));
        Assert.Equal("Refunds takes IPayment payment, and nothing registers IPayment with the key \"cash\". Resolving Refunds fails.", problem.Message);
    }

    [Fact]
    public async Task AnyKeyAnswersEveryKey()
    {
        var report = await FindAsync(Wiring("""
            services.AddKeyedSingleton<IPayment, CardPayment>(KeyedService.AnyKey);
            services.AddSingleton<Refunds>();
            """, "public sealed class Refunds([FromKeyedServices(\"cash\")] IPayment payment) { }\n"));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
    }

    [Fact]
    public async Task LoggingAndOptionsAreSuppliedOnlyWhenAdded()
    {
        const string extra = """
            public sealed class Settings { }
            public sealed class Orders(Microsoft.Extensions.Logging.ILogger<Orders> logger, Microsoft.Extensions.Options.IOptions<Settings> settings) { }

            """;
        var missing = await FindAsync(Wiring("services.AddSingleton<Orders>();", extra));
        Assert.Equal(["logger", "settings"], Of(missing, DiRegistrationProblemKinds.NotRegistered).Select(problem => problem.Message.Split(' ')[3].TrimEnd(',')));

        var added = await FindAsync(Wiring("services.AddLogging(); services.Configure<Settings>(settings => { }); services.AddSingleton<Orders>();", extra));
        Assert.Empty(Of(added, DiRegistrationProblemKinds.NotRegistered));
        Assert.All(added.Registrations.Single().Parameters, parameter => Assert.Equal(DiRegistrationStatuses.Supplied, parameter.Status));
    }

    [Fact]
    public async Task WithoutAnyRegistrationNothingIsReported()
    {
        var report = await FindAsync(Types + """
            public interface IClock { }
            public static class Use { public static object Get(IServiceProvider provider) => provider.GetRequiredService<IClock>(); }
            """);
        Assert.Empty(report.Problems);
    }

    [Fact]
    public async Task ScanningMakesTheSolutionsOwnTypesCannotTell()
    {
        var report = await FindAsync(Wiring("services.Scan(scan => { }); services.AddSingleton<Orders>();", """
            public interface IClock { }
            public sealed class Orders(IClock clock) { }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
        var clock = Parameter(report, "Orders", "clock");
        Assert.Equal(DiRegistrationStatuses.CannotTell, clock.Status);
        Assert.StartsWith("Scan at Source0.cs:", clock.Note);
    }

    [Fact]
    public async Task AHelperHandedAnAssemblyMakesTheSolutionsOwnTypesCannotTell()
    {
        var report = await FindAsync(Wiring("ThirdParty.ThirdPartyExtensions.AddFromAssembly(services, typeof(Orders).Assembly); services.AddSingleton<Orders>();", """
            public interface IClock { }
            public sealed class Orders(IClock clock) { }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
        Assert.Equal(DiRegistrationStatuses.CannotTell, Parameter(report, "Orders", "clock").Status);
    }

    [Fact]
    public async Task AHelperThatCannotBeFollowedMakesLibraryTypesCannotTellButNotTheSolutions()
    {
        var report = await FindAsync(Wiring("ThirdParty.ThirdPartyExtensions.AddThirdParty(services); services.AddSingleton<Orders>();", """
            public interface IOwn { }
            public sealed class Orders(ThirdParty.IThirdPartyClock clock, IOwn own) { }

            """));
        Assert.Equal(DiRegistrationStatuses.CannotTell, Parameter(report, "Orders", "clock").Status);
        Assert.Equal("AddThirdParty may register it: the finder cannot follow that call.", Parameter(report, "Orders", "clock").Note);
        var problem = Assert.Single(Of(report, DiRegistrationProblemKinds.NotRegistered));
        Assert.Contains("IOwn own", problem.Message);
    }

    [Fact]
    public async Task ARegistrationInAnotherCompositionCounts()
    {
        var report = await FindAsync(Types + """
            public interface IClock { }
            public sealed class SystemClock : IClock { }
            public sealed class Orders(IClock clock) { }
            public sealed class Startup
            {
                private readonly IServiceCollection _services = new ServiceCollection();
                public void AddCore() => _services.AddSingleton<IClock, SystemClock>();
                public void AddOrders() => _services.AddSingleton<Orders>();
            }
            """);
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
    }

    // ------------------------------------------------------------------ Captive dependencies

    private const string Graph = """
        public interface IUnitOfWork { }
        public sealed class UnitOfWork : IUnitOfWork { }
        public sealed class Pricing(IUnitOfWork work) { }
        public sealed class Cache(Pricing pricing) { }
        public sealed class DirectCache(IUnitOfWork work) { }

        """;

    [Fact]
    public async Task ASingletonTakingAScopedServiceIsCaptive()
    {
        var source = Wiring("services.AddScoped<IUnitOfWork, UnitOfWork>(); services.AddSingleton<DirectCache>();", Graph);
        var problem = Assert.Single(Of(await FindAsync(source), DiRegistrationProblemKinds.Captive));
        Assert.Equal("DirectCache is a singleton and takes IUnitOfWork, which is scoped (DirectCache (singleton) → UnitOfWork (scoped)). It keeps the first scope's instance for the life of the app.", problem.Message);
        Assert.Equal("AddSingleton", problem.Location.DisplayText);
        Assert.Equal("AddScoped", problem.Other?.DisplayText);
    }

    [Fact]
    public async Task ASingletonReachingAScopedServiceThroughATransientIsCaptive()
    {
        var report = await FindAsync(Wiring("services.AddScoped<IUnitOfWork, UnitOfWork>(); services.AddTransient<Pricing>(); services.AddSingleton<Cache>();", Graph));
        var problem = Assert.Single(Of(report, DiRegistrationProblemKinds.Captive));
        Assert.Contains("(Cache (singleton) → Pricing (transient) → UnitOfWork (scoped))", problem.Message);
    }

    [Fact]
    public async Task ASingletonBetweenStopsTheChainAndScopedTakingScopedIsFine()
    {
        var throughSingleton = await FindAsync(Wiring("services.AddScoped<IUnitOfWork, UnitOfWork>(); services.AddSingleton<Pricing>(); services.AddSingleton<Cache>();", Graph));
        // Pricing itself is captive; Cache is not reported for what Pricing holds.
        Assert.Equal(["Pricing"], Of(throughSingleton, DiRegistrationProblemKinds.Captive).Select(problem => problem.Service));
        var scoped = await FindAsync(Wiring("services.AddScoped<IUnitOfWork, UnitOfWork>(); services.AddScoped<DirectCache>();", Graph));
        Assert.Empty(Of(scoped, DiRegistrationProblemKinds.Captive));
    }

    [Fact]
    public async Task ADbContextIsScopedForTheCaptiveCheck()
    {
        var report = await FindAsync(Wiring("services.AddDbContext<ShopDb>(); services.AddSingleton<Reports>();", """
            public sealed class ShopDb : Microsoft.EntityFrameworkCore.DbContext { }
            public sealed class Reports(ShopDb db) { }

            """));
        Assert.Equal("Reports", Assert.Single(Of(report, DiRegistrationProblemKinds.Captive)).Service);
    }

    [Fact]
    public async Task AFactoryIsNotLookedInto()
    {
        var report = await FindAsync(Wiring("services.AddScoped<IUnitOfWork, UnitOfWork>(); services.AddSingleton<Pricing>(provider => new Pricing(new UnitOfWork()));", Graph));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.Captive));
    }

    /// <summary>The app and its tests, each with its own container.</summary>
    private static string AppAndTests(string app, string tests, string extra) => Types + extra + $$"""
        public static class App { public static void Configure(IServiceCollection services) { {{app}} } }
        public static class Tests { public static void Configure(IServiceCollection services) { {{tests}} } }
        """;

    private const string Plugins = """
        public interface IPlugin { }
        public sealed class Spelling : IPlugin { }
        public sealed class Grammar : IPlugin { }
        public sealed class Editor(IEnumerable<IPlugin> plugins) { }
        public sealed class Pricing(IPlugin plugin) { }

        """;

    [Fact]
    public async Task AnotherContainersScopedRegistrationDoesNotMakeASingletonCaptive()
    {
        var report = await FindAsync(AppAndTests(
            "services.AddTransient<IPlugin, Spelling>(); services.AddSingleton<Editor>(); services.AddSingleton<Pricing>();",
            "services.AddScoped<IPlugin, Grammar>();", Plugins));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.Captive));
        var editor = report.Registrations.Single(row => row.Implementation == "Editor");
        Assert.Equal(["Spelling"], Assert.Single(editor.Parameters).Registrations.Select(id => report.Registrations[id].Implementation));
        Assert.Equal(["Spelling"], Parameter(report, "Pricing", "plugin").Registrations.Select(id => report.Registrations[id].Implementation));

        // In the container that does register the scoped plugin, the singleton is captive.
        var tests = await FindAsync(AppAndTests("services.AddTransient<IPlugin, Spelling>();",
            "services.AddScoped<IPlugin, Grammar>(); services.AddSingleton<Editor>();", Plugins));
        Assert.Equal(["Editor"], Of(tests, DiRegistrationProblemKinds.Captive).Select(problem => problem.Service));
    }

    [Fact]
    public async Task AServiceOnlyAnotherContainerRegistersStillCountsButItsOwnComesFirst()
    {
        // The app registers no IPlugin: the tests' registration supplies it rather than a false "not registered".
        var report = await FindAsync(AppAndTests("services.AddSingleton<Pricing>();", "services.AddScoped<IPlugin, Grammar>();", Plugins));
        Assert.Equal(DiRegistrationStatuses.Registered, Parameter(report, "Pricing", "plugin").Status);
        Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
    }

    [Fact]
    public async Task ACycleThroughAnotherContainersRegistrationIsNotCircular()
    {
        const string extra = """
            public interface IA { }
            public interface IB { }
            public sealed class A(IEnumerable<IB> bs) : IA { }
            public sealed class B(IA a) : IB { }
            public sealed class FakeB : IB { }

            """;
        // In the tests' container A gets B and B gets A.
        var report = await FindAsync(AppAndTests("services.AddSingleton<IA, A>(); services.AddSingleton<IB, FakeB>();",
            "services.AddSingleton<IA, A>(); services.AddSingleton<IB, B>();", extra));
        Assert.Single(Of(report, DiRegistrationProblemKinds.Circular));

        // The app's A gets the app's FakeB only; the tests' B, which asks for A, is not in the app's list.
        var apart = await FindAsync(AppAndTests("services.AddSingleton<IA, A>(); services.AddSingleton<IB, FakeB>();",
            "services.AddSingleton<IB, B>();", extra));
        Assert.Empty(Of(apart, DiRegistrationProblemKinds.Circular));
    }

    // ------------------------------------------------------------------ What a host registers

    private static string Hosted(string body, string extra) => Types + extra + $$"""
        public static class Program
        {
            public static void Main() => Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
                .ConfigureServices((context, services) => { {{body}} });
        }
        """;

    private const string Caches = """
        public sealed class Catalog(Microsoft.Extensions.Caching.Memory.IMemoryCache cache) { }
        public sealed class Shared(Microsoft.Extensions.Caching.Distributed.IDistributedCache cache) { }
        public sealed class Reports(Microsoft.Extensions.Logging.ILogger<Reports> logger, Microsoft.Extensions.Hosting.IHostEnvironment environment) { }
        public sealed class Odd(Microsoft.Extensions.Hosting.Internal.IUnknownToTheFinder thing) { }

        """;

    private const string RegisterCaches = "services.AddSingleton<Catalog>(); services.AddSingleton<Shared>(); services.AddSingleton<Reports>(); services.AddSingleton<Odd>();";

    [Fact]
    public async Task AHostDoesNotRegisterACacheItsAddCallWouldBut()
    {
        var report = await FindAsync(Hosted(RegisterCaches, Caches));
        Assert.Equal(DiRegistrationStatuses.NotRegistered, Parameter(report, "Catalog", "cache").Status);
        Assert.Contains("AddMemoryCache", Parameter(report, "Catalog", "cache").Note);
        Assert.Equal(DiRegistrationStatuses.NotRegistered, Parameter(report, "Shared", "cache").Status);
        Assert.Equal(["Catalog", "Shared"], Of(report, DiRegistrationProblemKinds.NotRegistered).Select(problem => problem.Service).Order());
        // What the host does register is supplied; a framework type it may or may not register cannot be told.
        Assert.Equal([DiRegistrationStatuses.Supplied, DiRegistrationStatuses.Supplied],
            report.Registrations.Single(row => row.Implementation == "Reports").Parameters.Select(parameter => parameter.Status));
        Assert.Equal(DiRegistrationStatuses.CannotTell, Parameter(report, "Odd", "thing").Status);
    }

    [Fact]
    public async Task AddMemoryCacheSuppliesTheCacheWithOrWithoutAHost()
    {
        foreach (var source in new[] { Hosted("services.AddMemoryCache(); services.AddDistributedMemoryCache(); " + RegisterCaches, Caches),
            Wiring("services.AddMemoryCache(); services.AddDistributedMemoryCache(); services.AddSingleton<Catalog>(); services.AddSingleton<Shared>();", Caches) })
        {
            var report = await FindAsync(source);
            Assert.Equal(DiRegistrationStatuses.Supplied, Parameter(report, "Catalog", "cache").Status);
            Assert.Equal("AddMemoryCache registers it.", Parameter(report, "Catalog", "cache").Note);
            Assert.Equal(DiRegistrationStatuses.Supplied, Parameter(report, "Shared", "cache").Status);
            Assert.Empty(Of(report, DiRegistrationProblemKinds.NotRegistered));
            Assert.DoesNotContain(report.Registrations, row => row.Method is "AddMemoryCache" or "AddDistributedMemoryCache");
        }
    }

    // ------------------------------------------------------------------ Cycles

    [Fact]
    public async Task AChainOfConstructorsThatComesBackIsCircularAndReportedOnce()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IA, A>(); services.AddSingleton<IB, B>(); services.AddSingleton<IC, C>();", """
            public interface IA { } public interface IB { } public interface IC { }
            public sealed class A(IB b) : IA { }
            public sealed class B(IC c) : IB { }
            public sealed class C(IA a) : IC { }

            """));
        var problem = Assert.Single(Of(report, DiRegistrationProblemKinds.Circular));
        Assert.Equal("A → B → C → A: each constructor asks for the next, so resolving any of them fails.", problem.Message);
    }

    [Fact]
    public async Task AChainThatEndsIsNotCircular()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IA, A>(); services.AddSingleton<IB, B>(); services.AddSingleton<IC, C>();", """
            public interface IA { } public interface IB { } public interface IC { }
            public sealed class A(IB b, IC c) : IA { }
            public sealed class B(IC c) : IB { }
            public sealed class C : IC { }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.Circular));
    }

    [Fact]
    public async Task ADecoratorThroughAFactoryIsNotCircular()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<Foo>(); services.AddSingleton<IFoo>(provider => new Logged(provider.GetRequiredService<Foo>())); services.AddSingleton<Logged>();",
            "public sealed class Logged(IFoo inner) : IFoo { }\n"));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.Circular));
    }

    // ------------------------------------------------------------------ Duplicates

    [Fact]
    public async Task RegisteringTwiceTheSameWayIsReported()
    {
        var report = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.AddSingleton<IFoo, Foo>();
            """));
        var problem = Assert.Single(Of(report, DiRegistrationProblemKinds.Duplicate));
        Assert.Contains("IFoo → Foo (Singleton) is registered again the same way", problem.Message);
        Assert.True(problem.Location.Line > problem.Other!.Line);
    }

    [Fact]
    public async Task ADifferentImplementationOrLifetimeOrATryAddIsNotADuplicate()
    {
        var report = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.AddSingleton<IFoo, OtherFoo>();
            services.AddScoped<IPayment, CardPayment>();
            services.AddTransient<IPayment, CardPayment>();
            services.TryAddSingleton<IFoo, Foo>();
            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.Duplicate));
    }

    [Fact]
    public async Task AHelperCalledTwiceRegistersTwice()
    {
        var report = await FindAsync(Wiring("services.AddFoo(); services.AddFoo();", "public static class Foos { public static void AddFoo(this IServiceCollection services) => services.AddSingleton<IFoo, Foo>(); }\n"));
        Assert.Single(Of(report, DiRegistrationProblemKinds.Duplicate));
    }

    // ------------------------------------------------------------------ Possibly unused

    [Fact]
    public async Task AServiceNothingAsksForIsPossiblyUnused()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IFoo, Foo>();"));
        var problem = Assert.Single(Of(report, DiRegistrationProblemKinds.Unused));
        Assert.Equal("IFoo", problem.Service);
        Assert.StartsWith("Nothing in the solution asks for IFoo", problem.Message);
    }

    [Fact]
    public async Task AConstructorAGetServiceOrAGenericResolverIsAUse()
    {
        var report = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.AddSingleton<IPayment, CardPayment>();
            services.AddSingleton<Settings>();
            services.AddSingleton<Navigation>();
            services.AddSingleton<Shell>();
            """, """
            public sealed class Settings { }
            public sealed class Navigation(IServiceProvider provider)
            {
                public T Show<T>() where T : notnull => provider.GetRequiredService<T>();
            }
            public sealed class Shell(IFoo foo, Navigation navigation, IServiceProvider provider)
            {
                public void Start() { provider.GetService<IPayment>(); navigation.Show<Settings>(); }
            }
            public static class Program { public static void Main(IServiceProvider provider) => provider.GetRequiredService<Shell>(); }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.Unused));
        Assert.Contains(report.Uses, use => use.ServiceKey == "Settings" && use.Kind == DiRegistrationUseKinds.Generic && use.Display == "navigation.Show<Settings>(), which asks the container for it");
    }

    [Fact]
    public async Task HostedServicesAndLibraryServicesAreNotUnused()
    {
        var report = await FindAsync(Wiring("services.AddHostedService<Worker>(); services.AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory, Factory>();", """
            public sealed class Worker : Microsoft.Extensions.Hosting.IHostedService { }
            public sealed class Factory : Microsoft.Extensions.Logging.ILoggerFactory { }

            """));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.Unused));
    }

    [Fact]
    public async Task ATypeofOutsideTheRegistrationIsAUse()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<Settings>();", "public sealed class Settings { }\npublic static class Pages { public static Type Home = typeof(Settings); }\n"));
        Assert.Empty(Of(report, DiRegistrationProblemKinds.Unused));
        Assert.Contains(report.Uses, use => use.Kind == DiRegistrationUseKinds.TypeOf && use.ServiceKey == "Settings");
    }
}
