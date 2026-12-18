using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Removing what Find unused code reported: each kind of declaration, with what goes with it, and what the review is told.</summary>
public sealed class UnusedCodeRemovalTests
{
    private const string Main = "static class Program { static void Main() {} }";

    /// <summary>Removes the declarations named, and returns every changed file's new text with the plan's warnings.</summary>
    private static async Task<(Dictionary<string, string> Files, IReadOnlyList<string> Warnings)> RemoveAsync(UnusedCodeFixture fixture, params string[] names)
    {
        var solution = fixture.Build();
        var targets = new List<UnusedCodeTarget>();
        foreach (var name in names)
        foreach (var document in solution.Projects.SelectMany(project => project.Documents))
        {
            // The declaration's own name, as a finding gives it.
            var declared = (await document.GetSyntaxRootAsync())!.DescendantTokens().FirstOrDefault(token => token.ValueText == name
                && token.Parent is not Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax);
            if (declared.Parent is null) continue;
            targets.Add(new(document.FilePath!, declared.SpanStart, name, ""));
            break;
        }
        Assert.Equal(names.Length, targets.Count);
        var plan = await UnusedCodeRemoval.PlanAsync(solution, targets, CancellationToken.None);
        return (plan.Files.ToDictionary(pair => Path.GetFileName(pair.Key), pair => pair.Value.Text.WithChanges(pair.Value.Changes).ToString()), plan.Warnings);
    }

    [Fact]
    public async Task AMethodGoesWithItsAttributesAndDocumentation()
    {
        var (files, warnings) = await RemoveAsync(new UnusedCodeFixture().Code(Main, "Program.cs").Code("""
            class Shop
            {
                public static void Sell() {}

                /// <summary>Not called.</summary>
                [System.Obsolete("old")]
                void Spare() {}

                public static void Buy() {}
            }
            """), "Spare");
        Assert.Equal("""
            class Shop
            {
                public static void Sell() {}

                public static void Buy() {}
            }
            """, files["Code.cs"]);
        Assert.Empty(warnings);
    }

    [Fact]
    public async Task OneDeclaratorOfSeveralLeavesTheOthers()
    {
        var (files, _) = await RemoveAsync(new UnusedCodeFixture().Code(Main, "Program.cs").Code("""
            class Point
            {
                int _x, _spare, _y;
                int Sum() => _x + _y;
                static int Use() => new Point().Sum();
            }
            """), "_spare");
        Assert.Contains("    int _x, _y;", files["Code.cs"]);
    }

    [Fact]
    public async Task EveryDeclaratorRemovedRemovesTheField()
    {
        var (files, _) = await RemoveAsync(new UnusedCodeFixture().Code(Main, "Program.cs").Code("class Point\n{\n    int _a, _b;\n    static int Use() => new Point().GetHashCode();\n}\n"), "_a", "_b");
        Assert.Equal("class Point\n{\n    static int Use() => new Point().GetHashCode();\n}\n", files["Code.cs"]);
    }

    [Fact]
    public async Task APropertyAndAnEventFieldAreRemoved()
    {
        var (files, _) = await RemoveAsync(new UnusedCodeFixture().Code(Main, "Program.cs").Code(
            "class Model\n{\n    string Title { get; set; } = \"\";\n    event System.EventHandler? Changed;\n    static object Use() => new Model();\n}\n"), "Title", "Changed");
        Assert.Equal("class Model\n{\n    static object Use() => new Model();\n}\n", files["Code.cs"]);
    }

    [Fact]
    public async Task ATypeIsRemovedAndAFileLeftEmptyIsNamed()
    {
        var (files, warnings) = await RemoveAsync(new UnusedCodeFixture().Code(Main, "Program.cs").Code("using System;\nnamespace Shop;\n\ninternal class Ledger\n{\n    void Post() {}\n}\n", "Ledger.cs"), "Ledger");
        Assert.Equal("using System;\nnamespace Shop;\n\n", files["Ledger.cs"]);
        Assert.Contains(warnings, warning => warning.Contains("Ledger.cs now declares no types", StringComparison.Ordinal) && warning.Contains("cannot delete files", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRemainingEnumMembersKeepTheirValues()
    {
        const string code = """
            [System.Flags]
            enum Access
            {
                None,
                Read,
                Spare,
                Write,
                Both = Read | Write,
                Old = Spare + 1,
                After,
                Fixed = 40,
                Next,
            }
            static class Program { static void Main() { var all = new[] { Access.None, Access.Read, Access.Write, Access.Both, Access.Old, Access.After, Access.Fixed, Access.Next }; } }
            """;
        var (files, warnings) = await RemoveAsync(new UnusedCodeFixture().Code(code), "Spare");
        // Write would become 2 and After would follow a member that is gone; members already written out stay as they are.
        Assert.Contains("    None,\n    Read,\n    Write = 3,\n    Both = Read | Write,\n    Old = 3,\n    After,\n    Fixed = 40,\n    Next,\n", files["Code.cs"].ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.DoesNotContain(warnings, warning => warning.Contains("compiler", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EnumMembersTakeTheirCommas()
    {
        var (middle, _) = await RemoveAsync(new UnusedCodeFixture().Code("enum Size\n{\n    Small,\n    Medium,\n    Large\n}\nstatic class Program { static void Main() { var a = Size.Small; var b = Size.Large; } }"), "Medium");
        // Large keeps the value it had.
        Assert.StartsWith("enum Size\n{\n    Small,\n    Large = 2\n}", middle["Code.cs"]);
        var (last, _) = await RemoveAsync(new UnusedCodeFixture().Code("enum Size\n{\n    Small,\n    Medium,\n    Large\n}\nstatic class Program { static void Main() { var a = Size.Small; var b = Size.Medium; } }"), "Large");
        Assert.StartsWith("enum Size\n{\n    Small,\n    Medium\n}", last["Code.cs"]);
    }

    [Fact]
    public async Task EveryPartOfAPartialTypeIsRemoved()
    {
        var (files, _) = await RemoveAsync(new UnusedCodeFixture().Code(Main, "Program.cs")
            .Code("partial class Report\n{\n    void Print() {}\n}\n", "Report.cs").Code("class Keep {}\npartial class Report\n{\n    void Save() {}\n}\nclass Other { Keep? _keep; object? Use() => _keep; static object Make() => new Other(); }\n", "Report.Save.cs"), "Report");
        Assert.Equal("", files["Report.cs"]);
        Assert.Equal("class Keep {}\nclass Other { Keep? _keep; object? Use() => _keep; static object Make() => new Other(); }\n", files["Report.Save.cs"]);
    }

    [Fact]
    public async Task AnEmptyPartialPartIsLeftInPlace()
    {
        var (files, _) = await RemoveAsync(new UnusedCodeFixture().Code(Main, "Program.cs")
            .Code("partial class Shop\n{\n    void Spare() {}\n}\n", "Shop.Spare.cs").Code("partial class Shop { static object Make() => new Shop(); }", "Shop.cs"), "Spare");
        Assert.Equal("partial class Shop\n{\n}\n", files["Shop.Spare.cs"]);
    }

    [Fact]
    public async Task ATypeAndItsMemberChosenTogetherBecomeOneRemoval()
    {
        var fixture = new UnusedCodeFixture().Code(Main, "Program.cs").Code("class Spare\n{\n    void Run() {}\n}\n");
        var solution = fixture.Build();
        var found = await fixture.FindAsync(solution: solution);
        var type = found.Single("Spare");
        // The member is not listed under a listed type; chosen anyway, it goes with the type.
        int member = (await solution.Projects.Single().Documents.Single(document => document.Name == "Code.cs").GetTextAsync()).ToString().IndexOf("Run", StringComparison.Ordinal);
        var plan = await UnusedCodeRemoval.PlanAsync(solution, [new(type.Path, type.Start, "Spare", UnusedCodeKinds.Type), new(type.Path, member, "Run", UnusedCodeKinds.Method)], CancellationToken.None);
        var (_, (_, text, changes)) = Assert.Single(plan.Files);
        Assert.Equal("", text.WithChanges(changes).ToString());
    }

    [Fact]
    public async Task ErrorsTheRemovalWouldCauseAreReported()
    {
        // Only tests use it, so removing it breaks them: the review says so.
        var fixture = new UnusedCodeFixture().Project("Lib").Project("Lib.Tests", references: "Lib")
            .Code("namespace Lib; public static class Tax { public static int Rate() => 20; }", project: "Lib")
            .Code("namespace Lib.Tests; public class TaxTests { public int Check() => Lib.Tax.Rate(); }", project: "Lib.Tests");
        var solution = fixture.Build();
        var tax = (await fixture.FindAsync(new(LibraryPublicMembers: true), project: "Lib", solution: solution)).Single("Tax");
        Assert.Equal(UnusedCodeGroups.TestsOnly, tax.Group);
        var plan = await UnusedCodeRemoval.PlanAsync(solution, [new(tax.Path, tax.Start, tax.Name, tax.Kind)], CancellationToken.None);
        Assert.Contains(plan.Warnings, warning => warning.Contains("Lib.Tests", StringComparison.Ordinal) && warning.Contains("CS0234", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ADeclarationThatMovedIsRefused()
    {
        var fixture = new UnusedCodeFixture().Code(Main, "Program.cs").Code("class Spare {}");
        var solution = fixture.Build();
        var spare = (await fixture.FindAsync(solution: solution)).Single("Spare");
        var moved = await Assert.ThrowsAsync<InvalidOperationException>(() => UnusedCodeRemoval.PlanAsync(solution, [new(spare.Path, spare.Start + 1, spare.Name, spare.Kind)], CancellationToken.None));
        Assert.Contains("Find unused code again", moved.Message, StringComparison.Ordinal);
        var renamed = await Assert.ThrowsAsync<InvalidOperationException>(() => UnusedCodeRemoval.PlanAsync(solution, [new(spare.Path, spare.Start, "Other", spare.Kind)], CancellationToken.None));
        Assert.Contains("no longer where it was found", renamed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SeveralMembersOfOneTypeAreRemovedTogether()
    {
        var (files, warnings) = await RemoveAsync(new UnusedCodeFixture().Code(Main, "Program.cs").Code(
            "class Tools\n{\n    void First() {}\n\n    void Second() {}\n\n    void Third() {}\n    static object Make() => new Tools();\n}\n"), "First", "Third");
        Assert.Equal("class Tools\n{\n    void Second() {}\n\n    static object Make() => new Tools();\n}\n", files["Code.cs"]);
        Assert.Empty(warnings);
    }
}
