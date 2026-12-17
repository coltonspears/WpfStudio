using WpfStudio.Contracts;
using static WpfStudio.Workspace.Tests.DiRegistrationFormsTests;

namespace WpfStudio.Workspace.Tests;

/// <summary>"Used by": the places that ask for a registered service, each a link.</summary>
public sealed class DiRegistrationUsesTests
{
    [Fact]
    public async Task ConstructorsAndGetServiceCallsAreListedWithWhereTheyAre()
    {
        const string extra = """
            public sealed class Orders(IFoo foo) { }
            public sealed class Shell(IServiceProvider provider)
            {
                public void Start() => provider.GetRequiredService<IFoo>();
            }

            """;
        var source = Wiring("services.AddSingleton<IFoo, Foo>(); services.AddSingleton<Orders>();", extra);
        var report = await FindAsync(source);
        var uses = report.Uses.Where(use => use.ServiceKey == "IFoo").OrderBy(use => use.Location.Line).ToArray();
        Assert.Equal([(DiRegistrationUseKinds.Constructor, "Orders(IFoo foo)"), (DiRegistrationUseKinds.GetRequiredService, "provider.GetRequiredService<IFoo>()")],
            uses.Select(use => (use.Kind, use.Display)));
        Assert.Equal(DiRegistrationFixture.LineOf(source, "Orders(IFoo foo)"), uses[0].Location.Line);
        Assert.Equal(DiRegistrationFixture.PathOf("App", "Source0.cs"), uses[1].Location.Path);
    }

    [Fact]
    public async Task KeyedUsesCarryTheirKey()
    {
        var report = await FindAsync(Wiring("services.AddKeyedSingleton<IPayment, CardPayment>(\"card\");", """
            public sealed class Checkout([FromKeyedServices("card")] IPayment payment) { }
            public static class Use { public static object Get(IServiceProvider provider) => provider.GetRequiredKeyedService<IPayment>("card"); }

            """));
        Assert.Equal(["\"card\"", "\"card\""], report.Uses.Where(use => use.ServiceKey == "IPayment").Select(use => use.Key));
        Assert.DoesNotContain(report.Problems, problem => problem.Kind == DiRegistrationProblemKinds.NotRegistered);
    }

    [Fact]
    public async Task UsesOfAClosedGenericBelongToTheOpenRegistration()
    {
        var report = await FindAsync(Wiring("services.AddScoped(typeof(IRepository<>), typeof(Repository<>));",
            "public sealed class Order { }\npublic sealed class Orders(IRepository<Order> orders) { }\n"));
        var use = Assert.Single(report.Uses);
        Assert.Equal(("IRepository<T>", "Orders(IRepository<Order> orders)"), (use.ServiceKey, use.Display));
        Assert.DoesNotContain(report.Problems, problem => problem.Kind == DiRegistrationProblemKinds.Unused);
    }

    [Fact]
    public async Task AListParameterIsAUseOfItsElement()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IFoo, Foo>();", "public sealed class Orders(IEnumerable<IFoo> foos) { }\n"));
        Assert.Equal("Orders(IEnumerable<IFoo> foos)", Assert.Single(report.Uses, use => use.ServiceKey == "IFoo").Display);
    }

    [Fact]
    public async Task TypesNobodyRegistersAreNotListedAsUses()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IFoo, Foo>();", "public interface IClock { }\npublic sealed class Orders(IClock clock, IFoo foo) { }\n"));
        Assert.All(report.Uses, use => Assert.Equal("IFoo", use.ServiceKey));
    }

    [Fact]
    public async Task AGetServiceWithATypeInAVariableIsNamedAsALimit()
    {
        var report = await FindAsync(Wiring("services.AddSingleton<IFoo, Foo>();", "public static class Navigation { public static object Show(IServiceProvider provider, Type page) => provider.GetRequiredService(page); }\n"));
        Assert.Contains(report.Limits, limit => limit.StartsWith("1 GetService call name the type in a variable", StringComparison.Ordinal) || limit.StartsWith("1 GetService call names", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UsesAcrossProjectsAreFound()
    {
        using var fixture = DiRegistrationFixture.Create(
            new DiProject("Core", [], [("Contracts.cs", "public interface IClock { }\npublic sealed class Clock : IClock { }")]),
            new DiProject("App", ["Core"], [("App.cs", "public sealed class Orders(IClock clock) { }\npublic static class Startup { public static void Configure(IServiceCollection services) { services.AddSingleton<IClock, Clock>(); services.AddSingleton<Orders>(); } }")]));
        var report = await fixture.FindAsync();
        var use = Assert.Single(report.Uses, use => use.ServiceKey == "IClock");
        Assert.Equal(DiRegistrationFixture.PathOf("App", "App.cs"), use.Location.Path);
        Assert.Equal(DiRegistrationStatuses.Registered, report.Registrations.Single(row => row.Service == "Orders").Parameters.Single().Status);
    }
}
