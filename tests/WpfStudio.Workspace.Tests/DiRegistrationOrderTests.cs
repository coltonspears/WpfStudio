using WpfStudio.Contracts;
using static WpfStudio.Workspace.Tests.DiRegistrationFormsTests;

namespace WpfStudio.Workspace.Tests;

/// <summary>Which registration wins, which a TryAdd skips, and how helpers of the solution are followed, also across projects.</summary>
public sealed class DiRegistrationOrderTests
{
    private static IEnumerable<(string Implementation, string Role)> Roles(DiRegistrationReport report) => report.Registrations.Select(row => (row.Implementation, row.Role));

    [Fact]
    public async Task TheLastOfSeveralWinsAndTheOthersAreForIEnumerable()
    {
        var report = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.AddSingleton<IFoo, OtherFoo>();
            """));
        Assert.Equal([("Foo", DiRegistrationRoles.Enumerable), ("OtherFoo", DiRegistrationRoles.Wins)], Roles(report));
        Assert.Equal([1, 2], report.Registrations.Select(row => row.Order));
    }

    [Fact]
    public async Task ATryAddAfterARegistrationIsANoOp()
    {
        var report = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.TryAddSingleton<IFoo, OtherFoo>();
            """));
        Assert.Equal([("Foo", DiRegistrationRoles.Only), ("OtherFoo", DiRegistrationRoles.Ignored)], Roles(report));
    }

    [Fact]
    public async Task ATryAddFirstStillCountsAndALaterAddWins()
    {
        var report = await FindAsync(Wiring("""
            services.TryAddSingleton<IFoo, Foo>();
            services.AddSingleton<IFoo, OtherFoo>();
            """));
        Assert.Equal([("Foo", DiRegistrationRoles.Enumerable), ("OtherFoo", DiRegistrationRoles.Wins)], Roles(report));
    }

    [Fact]
    public async Task ATryAddOfAnotherServiceIsNotANoOp()
    {
        var report = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.TryAddSingleton<IPayment, CardPayment>();
            """));
        Assert.All(report.Registrations, row => Assert.Equal(DiRegistrationRoles.Only, row.Role));
    }

    [Fact]
    public async Task ReplaceTakesOutTheFirstAndRemoveAllTakesOutEveryOne()
    {
        var replaced = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.Replace(ServiceDescriptor.Singleton<IFoo, OtherFoo>());
            """));
        Assert.Equal([("Foo", DiRegistrationRoles.Removed), ("OtherFoo", DiRegistrationRoles.Only)], Roles(replaced));

        var removed = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.AddSingleton<IFoo, OtherFoo>();
            services.RemoveAll<IFoo>();
            """));
        Assert.Equal([("Foo", DiRegistrationRoles.Removed), ("OtherFoo", DiRegistrationRoles.Removed)], Roles(removed));
    }

    [Fact]
    public async Task TryAddEnumerableSkipsOnlyTheSameImplementation()
    {
        var report = await FindAsync(Wiring("""
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IFoo, Foo>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IFoo, Foo>());
            services.TryAddEnumerable(new[] { ServiceDescriptor.Singleton<IFoo, OtherFoo>() });
            """));
        Assert.Equal([("Foo", DiRegistrationRoles.Enumerable), ("Foo", DiRegistrationRoles.Ignored), ("OtherFoo", DiRegistrationRoles.Wins)], Roles(report));
    }

    [Fact]
    public async Task KeyedRegistrationsWinPerKey()
    {
        var report = await FindAsync(Wiring("""
            services.AddKeyedSingleton<IFoo, Foo>("a");
            services.AddKeyedSingleton<IFoo, OtherFoo>("b");
            services.TryAddKeyedSingleton<IFoo, OtherFoo>("a");
            """));
        Assert.Equal([("Foo", DiRegistrationRoles.Only), ("OtherFoo", DiRegistrationRoles.Ignored), ("OtherFoo", DiRegistrationRoles.Only)], Roles(report));
    }

    private const string ShopHelper = """
        public interface IOrders { }
        public sealed class Orders : IOrders { }
        public static class ShopServices
        {
            public static IServiceCollection AddShop(this IServiceCollection services)
            {
                services.AddScoped<IOrders, Orders>();
                return services;
            }
        }

        """;

    [Fact]
    public async Task AnExtensionMethodOfTheSolutionIsFollowedAndItsCallListedAsThrough()
    {
        var helper = ShopHelper;
        var root = Wiring("services.AddShop();");
        var report = await FindAsync(root, helper);
        var row = Assert.Single(report.Registrations);
        Assert.Equal(("IOrders", "Orders", "Composition.Configure"), (row.Service, row.Implementation, row.Composition));
        Assert.Equal(DiRegistrationFixture.PathOf("App", "Source1.cs"), row.Location.Path);
        Assert.Equal(DiRegistrationFixture.LineOf(helper, "AddScoped<IOrders"), row.Location.Line);
        var through = Assert.Single(row.Through);
        Assert.Equal(("AddShop", DiRegistrationFixture.PathOf("App", "Source0.cs"), DiRegistrationFixture.LineOf(root, "AddShop()")),
            (through.DisplayText, through.Path, through.Line));
    }

    [Fact]
    public async Task HelpersAreFollowedAcrossProjects()
    {
        using var fixture = DiRegistrationFixture.Create(
            new DiProject("Shop", [], [("ShopServices.cs", ShopHelper)]),
            new DiProject("App", ["Shop"], [("App.cs", "public static class Startup { public static void Configure(IServiceCollection services) => services.AddShop(); }")]));
        var row = Assert.Single((await fixture.FindAsync()).Registrations);
        Assert.Equal(DiRegistrationFixture.PathOf("Shop", "Shop.csproj"), row.ProjectPath);
        Assert.Equal(DiRegistrationFixture.PathOf("App", "App.csproj"), row.CompositionProjectPath);
        Assert.Equal("Startup.Configure", row.Composition);
        Assert.Equal("AddShop", Assert.Single(row.Through).DisplayText);
    }

    [Fact]
    public async Task AHelperCalledFromTwoCompositionsIsListedForEach()
    {
        var report = await FindAsync(ShopHelper + """
            public static class Desktop { public static void Configure(IServiceCollection services) => services.AddShop(); }
            public static class Tests { public static void Configure(IServiceCollection services) => services.AddShop(); }
            """);
        Assert.Equal(["Desktop.Configure", "Tests.Configure"], report.Registrations.Select(row => row.Composition));
        Assert.All(report.Registrations, row => Assert.Equal(DiRegistrationRoles.Only, row.Role));
    }

    [Fact]
    public async Task AHelpersRegistrationsRunWhereTheHelperIsCalled()
    {
        const string helper = """
            public static class More { public static void AddOther(this IServiceCollection services) => services.AddSingleton<IFoo, OtherFoo>(); }

            """;
        var before = await FindAsync(Wiring("""
            services.AddOther();
            services.AddSingleton<IFoo, Foo>();
            """, helper));
        Assert.Equal([("OtherFoo", DiRegistrationRoles.Enumerable), ("Foo", DiRegistrationRoles.Wins)], Roles(before).OrderBy(role => role.Role == DiRegistrationRoles.Wins));
        var after = await FindAsync(Wiring("""
            services.AddSingleton<IFoo, Foo>();
            services.AddOther();
            """, helper));
        Assert.Equal(DiRegistrationRoles.Wins, after.Registrations.Single(row => row.Implementation == "OtherFoo").Role);
    }

    [Fact]
    public async Task AGenericHelperRegistersWhatItsCallerNames()
    {
        var report = await FindAsync(Wiring("services.AddRepository<Order>();", """
            public sealed class Order { }
            public static class Repositories
            {
                public static IServiceCollection AddRepository<T>(this IServiceCollection services) where T : class => services.AddScoped<IRepository<T>, Repository<T>>();
            }

            """));
        var row = Assert.Single(report.Registrations);
        Assert.Equal(("IRepository<Order>", "Repository<Order>"), (row.Service, row.Implementation));
    }

    [Fact]
    public async Task AGenericHelperNobodyCallsIsLeftOutAndSaysSo()
    {
        var report = await FindAsync(Types + """
            public static class Repositories
            {
                public static IServiceCollection AddRepository<T>(this IServiceCollection services) where T : class => services.AddScoped<IRepository<T>, Repository<T>>();
            }
            """);
        Assert.Empty(report.Registrations);
        Assert.Contains("1 registration in a generic helper nobody calls was left out", report.Limits);
    }

    [Fact]
    public async Task AStaticHelperThatTakesTheCollectionIsFollowed()
    {
        var report = await FindAsync(Wiring("Register(services);", "").Replace("public static void Configure", "static void Register(IServiceCollection s) => s.AddTransient<IFoo, Foo>();\n    public static void Configure"));
        var row = Assert.Single(report.Registrations);
        Assert.Equal(("IFoo", "Composition.Configure", "Register"), (row.Service, row.Composition, Assert.Single(row.Through).DisplayText));
    }

    [Fact]
    public async Task AHelperThatCallsItselfIsReadOnce()
    {
        var report = await FindAsync(Types + """
            public static class Loop
            {
                public static void AddLoop(this IServiceCollection services, int depth)
                {
                    services.AddSingleton<IFoo, Foo>();
                    if (depth > 0) services.AddLoop(depth - 1);
                }
            }
            public static class Composition { public static void Configure(IServiceCollection services) => services.AddLoop(3); }
            """);
        var row = Assert.Single(report.Registrations);
        Assert.Equal("Composition.Configure", row.Composition);
    }

    [Fact]
    public async Task LocalFunctionsAreFollowedLikeMethods()
    {
        var report = await FindAsync(Wiring("""
            AddFoos(services);
            static void AddFoos(IServiceCollection inner) => inner.AddSingleton<IFoo, Foo>();
            """));
        var row = Assert.Single(report.Registrations);
        Assert.Equal(("Composition.Configure", "AddFoos"), (row.Composition, Assert.Single(row.Through).DisplayText));
    }

    [Fact]
    public async Task ScanningIsOneRowThatSaysSo()
    {
        var report = await FindAsync(Wiring("services.Scan(scan => { });"));
        var row = Assert.Single(report.Registrations);
        Assert.Equal((DiRegistrationKinds.Scanning, "registers by scanning", "Scan", DiRegistrationRoles.Unknown), (row.ImplementationKind, row.Implementation, row.Method, row.Role));
        Assert.Contains(report.Limits, limit => limit.StartsWith("Scan at Source0.cs:", StringComparison.Ordinal) && limit.Contains("cannot tell", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALoopOverTypesIsScanning()
    {
        var report = await FindAsync(Wiring("foreach (var type in typeof(Foo).Assembly.GetTypes()) services.AddTransient(type);"));
        var row = Assert.Single(report.Registrations);
        Assert.Equal(DiRegistrationKinds.Scanning, row.ImplementationKind);
    }

    [Fact]
    public async Task AHelperOfALibraryIsListedAsNotFollowed()
    {
        var report = await FindAsync(Wiring("ThirdParty.ThirdPartyExtensions.AddThirdParty(services);"));
        var row = Assert.Single(report.Registrations);
        Assert.Equal((DiRegistrationKinds.Helper, "AddThirdParty"), (row.ImplementationKind, row.Method));
        Assert.Contains(report.Limits, limit => limit.StartsWith("AddThirdParty at Source0.cs:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFileThatNeverSaysServiceIsReadWhenItRegisters()
    {
        // The collection is a field declared in another part of the class; the registering files never name its type, and the last
        // one only calls a helper declared elsewhere.
        var report = await FindAsync(Types + """
            public sealed class Orders(IFoo foo, IPayment payment) { }
            public sealed partial class Startup
            {
                private readonly IServiceCollection _di = new ServiceCollection();
                private static void Wire(IServiceCollection collection) => collection.AddSingleton<IPayment, CardPayment>();
            }
            """, """
            public sealed partial class Startup
            {
                public void Configure() { _di.AddSingleton<IFoo, Foo>(); _di.AddSingleton<Orders>(); }
            }
            """, """
            public sealed partial class Startup
            {
                public void Finish() => Wire(_di);
            }
            """);
        Assert.DoesNotContain("ervice", DiRegistrationFixture.Usings, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["CardPayment", "Foo", "Orders"], report.Registrations.Select(row => row.Implementation).Order());
        Assert.Equal("Startup.Configure", report.Registrations.Single(row => row.Implementation == "Foo").Composition);
        Assert.Equal("Startup.Finish", report.Registrations.Single(row => row.Implementation == "CardPayment").Composition);
        Assert.DoesNotContain(report.Problems, problem => problem.Kind == DiRegistrationProblemKinds.NotRegistered);
    }
}
