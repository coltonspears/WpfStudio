using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Sync namespaces with folders over small in-memory solutions: the namespace each file gets, the C# and XAML uses that follow,
/// what is skipped or left alone and why, and that the result still compiles.
/// </summary>
public sealed class TypeFileNamespaceSyncTests
{
    private static async Task<(Dictionary<string, string> After, TypeFileSyncPlan Plan)> SyncAsync(TypeFileFixture fixture, TypeFileScope scope = TypeFileScope.Solution,
        string? path = null, string? projectPath = null, bool updateXaml = true, IReadOnlyList<TypeFileXamlFile>? xaml = null)
    {
        var plan = await TypeFileNamespaceSync.PlanAsync(fixture.Solution, new TypeFileSyncRequest(scope, path, projectPath, updateXaml), xaml ?? []);
        var after = plan.Files.ToDictionary(file => file.Path, file => TypeFileFixture.Apply(file.Before, file.Edits), StringComparer.OrdinalIgnoreCase);
        return (after, plan);
    }

    private static async Task AssertCompilesAsync(TypeFileFixture fixture, IReadOnlyDictionary<string, string> after)
    {
        Assert.Empty(await TypeFileFixture.ErrorsAsync(fixture.Solution));
        Assert.Empty(await TypeFileFixture.ErrorsAsync(fixture.With(after)));
    }

    [Fact]
    public async Task AFileScopedNamespaceFollowsItsFolderAndItsUsersGetAUsing()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic class Customer { }\n");
        fixture.File(app, "Program.cs", "namespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n}\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Equal("namespace App.Models;\n\npublic class Customer { }\n", after[fixture.PathOf(app, "Models/Customer.cs")]);
        Assert.Equal("using App.Models;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n}\n", after[fixture.PathOf(app, "Program.cs")]);
        Assert.Equal(1, plan.Moved);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task ABlockNamespaceKeepsItsForm()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App\n{\n    public class Customer { }\n}\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.Equal("namespace App.Models\n{\n    public class Customer { }\n}\n", after[fixture.PathOf(app, "Models/Customer.cs")]);
    }

    [Fact]
    public async Task NestedFoldersMakeNestedNamespaces()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Sales/Order.cs", "namespace App;\n\npublic class Order { }\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.Contains("namespace App.Models.Sales;", after[fixture.PathOf(app, "Models/Sales/Order.cs")]);
    }

    [Theory]
    [InlineData("My Folder", "App.My_Folder")]
    [InlineData("1st", "App._1st")]
    [InlineData("class", "App._class")]
    [InlineData("Ünïcode", "App.Ünïcode")]
    public async Task FolderNamesAreMadeValidIdentifiers(string folder, string expected)
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, folder + "/Thing.cs", "namespace App;\n\npublic class Thing { }\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.Contains($"namespace {expected};", after[fixture.PathOf(app, folder + "/Thing.cs")]);
    }

    [Fact]
    public async Task TheRootNamespaceOfTheProjectIsUsed()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App", rootNamespace: "Contoso.Shop");
        fixture.File(app, "Models/Customer.cs", "namespace App.Models;\n\npublic class Customer { }\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.Contains("namespace Contoso.Shop.Models;", after[fixture.PathOf(app, "Models/Customer.cs")]);
    }

    [Fact]
    public async Task WithoutARootNamespaceTheAssemblyNameIsUsed()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App", assemblyName: "Contoso.App");
        fixture.File(app, "Models/Customer.cs", "namespace App.Models;\n\npublic class Customer { }\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.Contains("namespace Contoso.App.Models;", after[fixture.PathOf(app, "Models/Customer.cs")]);
    }

    [Fact]
    public async Task AFileThatAlreadyMatchesIsNotChanged()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App.Models;\n\npublic class Customer { }\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Empty(after);
        Assert.Equal(0, plan.Moved);
    }

    [Fact]
    public async Task QualifiedNamesAliasesUsingStaticAndCrefsAreRewritten()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic class Customer { public static int Count; }\n");
        fixture.File(app, "Program.cs", """
            using static App.Customer;
            using Buyer = App.Customer;

            namespace Other;

            /// <summary>Makes a <see cref="App.Customer"/>.</summary>
            public static class Program
            {
                public static App.Customer Create() => new global::App.Customer();
                public static Buyer Again() => new Buyer();
                public static int Total => Count + App.Customer.Count;
                public static System.Type Kind => typeof(App.Customer);
            }

            """);
        var (after, _) = await SyncAsync(fixture);
        var program = after[fixture.PathOf(app, "Program.cs")];
        Assert.Contains("using static App.Models.Customer;", program);
        Assert.Contains("using Buyer = App.Models.Customer;", program);
        Assert.Contains("<see cref=\"App.Models.Customer\"/>", program);
        Assert.Contains("public static App.Models.Customer Create() => new global::App.Models.Customer();", program);
        Assert.Contains("Count + App.Models.Customer.Count", program);
        Assert.Contains("typeof(App.Models.Customer)", program);
        Assert.DoesNotContain("using App.Models;", program);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task ASimpleNameInACrefGetsTheUsingItNeeds()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic class Customer { }\n");
        fixture.File(app, "Notes.cs", "namespace App;\n\n/// <summary>See <see cref=\"Customer\"/>.</summary>\npublic class Notes { }\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.StartsWith("using App.Models;\n\nnamespace App;", after[fixture.PathOf(app, "Notes.cs")]);
    }

    [Fact]
    public async Task AUsingOfTheOldNamespaceIsReplacedWhenTheOldNamespaceEmpties()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App.Data;\n\npublic class Customer { }\n");
        fixture.File(app, "Program.cs", "using System;\nusing App.Data;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n    public static DateTime When => DateTime.Now;\n}\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.Equal("using System;\nusing App.Models;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n    public static DateTime When => DateTime.Now;\n}\n",
            after[fixture.PathOf(app, "Program.cs")]);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task AUsingStillNeededForOtherTypesStays()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App.Data;\n\npublic class Customer { }\n");
        fixture.File(app, "Data/Store.cs", "namespace App.Data;\n\npublic class Store { }\n");
        fixture.File(app, "Program.cs", "using App.Data;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n    public static Store Open() => new Store();\n}\n");
        var (after, _) = await SyncAsync(fixture);
        var program = after[fixture.PathOf(app, "Program.cs")];
        Assert.Contains("using App.Data;", program);
        Assert.Contains("using App.Models;", program);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task AnUnusedUsingThatTheChangeDidNotAffectStays()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic class Customer { }\n");
        fixture.File(app, "Program.cs", "using System.Text;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n}\n");
        var (after, _) = await SyncAsync(fixture);
        var program = after[fixture.PathOf(app, "Program.cs")];
        Assert.Contains("using System.Text;", program);
        Assert.Contains("using App.Models;", program);
    }

    [Fact]
    public async Task AMovedFileGetsAUsingForTheTypesItLeavesBehind()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Settings.cs", "namespace App;\n\npublic class Settings { }\n");
        fixture.File(app, "Models/Customer.cs", "namespace App.Data;\n\npublic class Customer { public Settings? Options; public Order? Last; }\n");
        fixture.File(app, "Data/Order.cs", "namespace App.Data;\n\npublic class Order { }\n");
        var (after, _) = await SyncAsync(fixture, TypeFileScope.CurrentFile, fixture.PathOf(app, "Models/Customer.cs"));
        Assert.Equal("using App.Data;\n\nnamespace App.Models;\n\npublic class Customer { public Settings? Options; public Order? Last; }\n", after[fixture.PathOf(app, "Models/Customer.cs")]);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task UsingsAreAddedBesideTheNamespacesOwnUsingsInOrder()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic class Customer { }\n");
        fixture.File(app, "Views/Screen.cs", "namespace App.Views\n{\n    using System;\n    using App.Zeta;\n\n    public class Screen { public Customer? Shown; public DateTime At; public Z? Last; }\n}\n");
        fixture.File(app, "Zeta/Z.cs", "namespace App.Zeta;\n\npublic class Z { }\n");
        var (after, _) = await SyncAsync(fixture, TypeFileScope.CurrentFile, fixture.PathOf(app, "Models/Customer.cs"));
        Assert.Equal("namespace App.Views\n{\n    using System;\n    using App.Models;\n    using App.Zeta;\n\n    public class Screen { public Customer? Shown; public DateTime At; public Z? Last; }\n}\n",
            after[fixture.PathOf(app, "Views/Screen.cs")]);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task AGlobalUsingGainsTheNewNamespaceAndLosesTheEmptiedOne()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "GlobalUsings.cs", "global using System;\nglobal using App.Common;\n");
        fixture.File(app, "Shared/Thing.cs", "namespace App.Common;\n\npublic class Thing { }\n");
        fixture.File(app, "Program.cs", "namespace App.Main;\n\npublic static class Program\n{\n    public static Thing Make() => new Thing();\n}\n");
        var (after, _) = await SyncAsync(fixture, TypeFileScope.CurrentFolder, fixture.PathOf(app, "Shared/Thing.cs"));
        Assert.Equal("global using System;\nglobal using App.Shared;\n", after[fixture.PathOf(app, "GlobalUsings.cs")]);
        Assert.False(after.ContainsKey(fixture.PathOf(app, "Program.cs")));
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task ExtensionMethodsThatMoveBringTheirUsing()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Extensions/TextExtensions.cs", "namespace App;\n\npublic static class TextExtensions { public static string Shout(this string text) => text + \"!\"; }\n");
        fixture.File(app, "Program.cs", "namespace App;\n\npublic static class Program\n{\n    public static string Hello => \"hello\".Shout();\n}\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.StartsWith("using App.Extensions;", after[fixture.PathOf(app, "Program.cs")]);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task AttributesWrittenWithoutTheirSuffixAreFound()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Markers/AuditedAttribute.cs", "namespace App;\n\npublic sealed class AuditedAttribute : System.Attribute { }\n");
        fixture.File(app, "Program.cs", "namespace App;\n\n[Audited]\npublic static class Program { }\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.Equal("using App.Markers;\n\nnamespace App;\n\n[Audited]\npublic static class Program { }\n", after[fixture.PathOf(app, "Program.cs")]);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task UsersInAnotherProjectFollow()
    {
        using var fixture = new TypeFileFixture();
        var lib = fixture.Project("Lib");
        fixture.File(lib, "Models/Customer.cs", "namespace Lib;\n\npublic class Customer { }\n");
        var app = fixture.Project("App", references: [lib]);
        fixture.File(app, "Program.cs", "using Lib;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n    public static Lib.Customer Again() => new();\n}\n");
        var (after, _) = await SyncAsync(fixture);
        Assert.Equal("using Lib.Models;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n    public static Lib.Models.Customer Again() => new();\n}\n",
            after[fixture.PathOf(app, "Program.cs")]);
        await AssertCompilesAsync(fixture, after);
    }

    [Fact]
    public async Task AWholeSolutionWithSeveralFoldersStillCompiles()
    {
        using var fixture = new TypeFileFixture();
        var lib = fixture.Project("Lib", rootNamespace: "Contoso");
        fixture.File(lib, "Models/Customer.cs", "namespace Contoso;\n\npublic class Customer { public Order? Last; public Address? Home; }\n");
        fixture.File(lib, "Models/Order.cs", "namespace Contoso;\n\npublic class Order { public Customer? Owner; }\n");
        fixture.File(lib, "Geography/Address.cs", "namespace Contoso;\n\npublic record Address(string Street);\n");
        fixture.File(lib, "Services/Shop.cs", "using System.Collections.Generic;\n\nnamespace Contoso;\n\npublic class Shop\n{\n    public List<Order> Orders { get; } = [];\n    public Customer? Find(Address address) => null;\n}\n");
        var app = fixture.Project("App", references: [lib]);
        fixture.File(app, "Program.cs", "using Contoso;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Shop Shop { get; } = new();\n    public static Order First => Shop.Orders[0];\n}\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Equal(4, plan.Moved);
        Assert.Empty(plan.Notes);
        await AssertCompilesAsync(fixture, after);
        Assert.Contains("using Contoso.Models;", after[fixture.PathOf(lib, "Services/Shop.cs")]);
        Assert.Contains("using Contoso.Geography;", after[fixture.PathOf(lib, "Models/Customer.cs")]);
        var program = after[fixture.PathOf(app, "Program.cs")];
        Assert.Contains("using Contoso.Services;", program);
        Assert.Contains("using Contoso.Models;", program);
        Assert.DoesNotContain("using Contoso;", program);
    }

    [Fact]
    public async Task ATypeOfTheSameNameInTheNewNamespaceLeavesTheFileAlone()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic class Customer { }\n");
        fixture.File(app, "Legacy/Customer2.cs", "namespace App.Models;\n\npublic class Customer { }\n");
        var (after, plan) = await SyncAsync(fixture, TypeFileScope.CurrentFile, fixture.PathOf(app, "Models/Customer.cs"));
        Assert.Empty(after);
        Assert.Contains(plan.Notes, note => note.Contains("Customer.cs", StringComparison.Ordinal) && note.Contains("already exists in App.Models", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANameThatWouldBindToAnotherTypeLeavesTheFileAlone()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic class Customer { }\n");
        fixture.File(app, "Other/Customer.cs", "namespace App.Other;\n\npublic class Customer { }\n");
        fixture.File(app, "Program.cs", "using App.Other;\n\nnamespace App;\n\npublic static class Program\n{\n    public static Customer Create() => new Customer();\n}\n");
        var (after, plan) = await SyncAsync(fixture, TypeFileScope.CurrentFile, fixture.PathOf(app, "Models/Customer.cs"));
        Assert.Empty(after);
        Assert.Contains(plan.Notes, note => note.StartsWith("Left alone: Customer.cs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANameThatWouldBecomeAmbiguousLeavesTheFileAlone()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App.Data;\n\npublic class Customer { }\n");
        fixture.File(app, "Models/Thing.cs", "namespace App.Models;\n\npublic class Thing { }\n");
        fixture.File(app, "Other/Thing.cs", "namespace App.Other;\n\npublic class Thing { }\n");
        // Program needs App.Models for Customer, and that using would make its Thing ambiguous with App.Other.Thing.
        fixture.File(app, "Main/Program.cs", "using App.Data;\nusing App.Other;\n\nnamespace App.Main;\n\npublic static class Program\n{\n    public static Customer? Who;\n    public static Thing? What;\n}\n");
        var (after, plan) = await SyncAsync(fixture, TypeFileScope.CurrentFile, fixture.PathOf(app, "Models/Customer.cs"));
        Assert.Empty(after);
        Assert.Contains(plan.Notes, note => note.StartsWith("Left alone: Customer.cs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APartialTypeSplitAcrossFoldersIsLeftAlone()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic partial class Customer { }\n");
        fixture.File(app, "Customer.Rules.cs", "namespace App;\n\npublic partial class Customer { }\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Empty(after);
        Assert.Contains(plan.Notes, note => note.Contains("partial", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LinkedGeneratedAndMultiNamespaceFilesAreSkippedAndCounted()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "../Shared/Linked.cs", "namespace Shared;\n\npublic class Linked { }\n");
        fixture.File(app, "Generated/Client.g.cs", "namespace Wrong;\n\npublic class Generated { }\n");
        fixture.File(app, "Models/Two.cs", "namespace A { public class X { } }\nnamespace B { public class Y { } }\n");
        fixture.File(app, "Models/None.cs", "public class Loose { }\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Empty(after);
        Assert.Contains("Skipped 1 file outside their project's folder (linked files).", plan.Notes);
        Assert.Contains("Skipped 1 file that are generated.", plan.Notes);
        Assert.Contains("Skipped 1 file that declare more than one namespace.", plan.Notes);
        Assert.Contains("Skipped 1 file that declare no namespace.", plan.Notes);
        Assert.Equal(4, plan.Skipped);
    }

    [Fact]
    public async Task FoldersThatProvideNoNamespaceAreSkipped()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.Disk(fixture.ProjectFile("App"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <Folder Include="Shared\" NamespaceProvider="false" />
                <Folder Include="Common"><NamespaceProvider>false</NamespaceProvider></Folder>
              </ItemGroup>
            </Project>
            """);
        fixture.File(app, "Shared/Inner/Helper.cs", "namespace App;\n\npublic class Helper { }\n");
        fixture.File(app, "Common/Tool.cs", "namespace App;\n\npublic class Tool { }\n");
        fixture.File(app, "Models/Customer.cs", "namespace App;\n\npublic class Customer { }\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Single(after);
        Assert.Contains("Skipped 2 files in folders that do not provide a namespace.", plan.Notes);
    }

    [Fact]
    public async Task TheScopeDecidesWhichFilesMove()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        var other = fixture.Project("Other");
        fixture.File(app, "Models/A.cs", "namespace App;\n\npublic class A { }\n");
        fixture.File(app, "Models/Deep/B.cs", "namespace App;\n\npublic class B { }\n");
        fixture.File(app, "Views/C.cs", "namespace App;\n\npublic class C { }\n");
        fixture.File(other, "Models/D.cs", "namespace Other;\n\npublic class D { }\n");
        async Task<int> Moved(TypeFileScope scope) => (await SyncAsync(fixture, scope, fixture.PathOf(app, "Models/A.cs"), fixture.ProjectFile("App"))).Plan.Moved;
        Assert.Equal(1, await Moved(TypeFileScope.CurrentFile));
        Assert.Equal(2, await Moved(TypeFileScope.CurrentFolder));
        Assert.Equal(3, await Moved(TypeFileScope.CurrentProject));
        Assert.Equal(4, await Moved(TypeFileScope.Solution));
        // Without a project named, the current project is the current file's.
        Assert.Equal(3, (await SyncAsync(fixture, TypeFileScope.CurrentProject, fixture.PathOf(app, "Models/A.cs"))).Plan.Moved);
    }

    [Fact]
    public async Task XamlXmlnsAndXClassFollowTheCodeBehind()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Views/MainWindow.xaml.cs", "namespace App;\n\npublic partial class MainWindow { }\n");
        fixture.File(app, "Views/CustomerView.cs", "namespace App;\n\npublic class CustomerView { }\n");
        var window = new TypeFileXamlFile(fixture.PathOf(app, "Views/MainWindow.xaml"),
            "<Window x:Class=\"App.MainWindow\" xmlns:local=\"clr-namespace:App\"><local:CustomerView /></Window>", 3, "App");
        var (after, plan) = await SyncAsync(fixture, xaml: [window]);
        Assert.Equal(2, plan.Moved);
        Assert.Equal("<Window x:Class=\"App.Views.MainWindow\" xmlns:local=\"clr-namespace:App.Views\"><local:CustomerView /></Window>", after[window.Path]);
        Assert.Contains("namespace App.Views;", after[fixture.PathOf(app, "Views/MainWindow.xaml.cs")]);
    }

    [Fact]
    public async Task ACodeBehindWithoutItsXamlStays()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Views/MainWindow.xaml.cs", "namespace App;\n\npublic partial class MainWindow { }\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Empty(after);
        Assert.Contains(plan.Notes, note => note.Contains("code-behind", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutXamlUpdatesCodeBehindStaysAndTheReviewSaysSo()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Views/MainWindow.xaml.cs", "namespace App;\n\npublic partial class MainWindow { }\n");
        fixture.File(app, "Views/CustomerView.cs", "namespace App;\n\npublic class CustomerView { }\n");
        var window = new TypeFileXamlFile(fixture.PathOf(app, "Views/MainWindow.xaml"),
            "<Window x:Class=\"App.MainWindow\" xmlns:local=\"clr-namespace:App\"><local:CustomerView /></Window>", 0, "App");
        var (after, plan) = await SyncAsync(fixture, updateXaml: false, xaml: [window]);
        Assert.False(after.ContainsKey(window.Path));
        Assert.False(after.ContainsKey(fixture.PathOf(app, "Views/MainWindow.xaml.cs")));
        Assert.True(after.ContainsKey(fixture.PathOf(app, "Views/CustomerView.cs")));
        Assert.Contains(plan.Notes, note => note.StartsWith("XAML was not updated", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AXamlPrefixThatWouldSplitLeavesTheMovingTypeAlone()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Views/CustomerView.cs", "namespace App;\n\npublic class CustomerView { }\n");
        fixture.File(app, "Settings.cs", "namespace App;\n\npublic class Settings { }\n");
        var page = new TypeFileXamlFile(fixture.PathOf(app, "Page.xaml"),
            "<Page xmlns:local=\"clr-namespace:App\"><local:CustomerView /><local:Settings /></Page>", 0, "App");
        var (after, plan) = await SyncAsync(fixture, xaml: [page]);
        Assert.Empty(after);
        Assert.Contains(plan.Notes, note => note.StartsWith("Left alone: CustomerView.cs: Page.xaml", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NothingInScopeGivesNoFiles()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "Program.cs", "namespace App;\n\npublic static class Program { }\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Empty(after);
        Assert.Equal(0, plan.Skipped);
    }

    [Fact]
    public void NonProviderFoldersAreReadFromTheProjectFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WpfStudio-TypeFiles-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var project = Path.Combine(folder, "App.csproj");
            File.WriteAllText(project, "<Project><ItemGroup><Folder Include=\"A\\B\\\" NamespaceProvider=\"False\" /><Folder Include=\"C\" /></ItemGroup></Project>");
            Assert.Equal([Path.Combine(folder, "A", "B")], TypeFileNamespaceSync.NonProviderFolders(project));
            File.WriteAllText(project, "<Project><broken");
            Assert.Empty(TypeFileNamespaceSync.NonProviderFolders(project));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task RootNamespaceComesFromTheProject()
    {
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App", rootNamespace: "Root.Space");
        var bare = fixture.Project("My-App.Core");
        Assert.Equal("Root.Space", TypeFileNamespaceSync.RootNamespace(fixture.Solution.GetProject(app)!));
        Assert.Equal("My_App.Core", TypeFileNamespaceSync.RootNamespace(fixture.Solution.GetProject(bare)!));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task BuildOutputUnderObjIsNeitherMovedNorCounted()
    {
        // What a restored and built SDK project adds to the compilation: assembly attributes and assembly info under obj.
        using var fixture = new TypeFileFixture();
        var app = fixture.Project("App");
        fixture.File(app, "obj/Debug/net10.0/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs", "using System;\n[assembly: global::System.Runtime.Versioning.TargetFrameworkAttribute(\".NETCoreApp,Version=v10.0\")]\n");
        fixture.File(app, "obj/Debug/net10.0/App.AssemblyInfo.cs", "using System;\nusing System.Reflection;\n[assembly: AssemblyTitle(\"App\")]\n");
        fixture.File(app, "obj/Debug/net10.0/App.GlobalUsings.g.cs", "global using global::System;\n");
        fixture.File(app, "obj/Debug/net10.0/App.Designer.g.cs", "namespace App.Obj.Debug { public class Generated { } }\n");
        fixture.File(app, "Models/Customer.cs", "namespace App.Models;\n\npublic class Customer { }\n");
        var (after, plan) = await SyncAsync(fixture);
        Assert.Empty(after);
        Assert.Equal(0, plan.Moved);
        Assert.Equal(0, plan.Skipped);
        Assert.Empty(plan.Notes);
    }
}
