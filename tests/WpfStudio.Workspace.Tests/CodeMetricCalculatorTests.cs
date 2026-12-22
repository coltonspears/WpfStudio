using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.CodeMetrics;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// What the language worker measures, one construct per test, from small sources whose numbers were counted by hand. Line
/// numbers in the comments are zero-based, as Roslyn counts them.
/// </summary>
public sealed class CodeMetricCalculatorTests
{
    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "WpfStudio.CodeMetricFixture");

    [Theory]
    [InlineData("", 1)]
    [InlineData("if (a > 0) b++;", 2)]
    [InlineData("if (a > 0) b++; else b--;", 2)]
    [InlineData("if (a > 0) b++; else if (a < 0) b--;", 3)]
    [InlineData("switch (a) { case 1: case 2: b++; break; default: break; }", 3)]
    [InlineData("switch (o) { case int k when k > 0: b++; break; }", 2)]
    [InlineData("var c = a > 0 && b > 0;", 2)]
    [InlineData("var c = a > 0 || b > 0;", 2)]
    [InlineData("var c = a & b;", 1)]
    [InlineData("b = a > 0 ? 1 : 2;", 2)]
    [InlineData("s = s ?? \"x\";", 2)]
    [InlineData("s ??= \"x\";", 2)]
    [InlineData("var n = s?.Length;", 2)]
    [InlineData("for (var i = 0; i < a; i++) b++;", 2)]
    [InlineData("foreach (var item in items) b += item;", 2)]
    [InlineData("foreach (var (x, y) in pairs) b += x;", 2)]
    [InlineData("while (a > 0) a--;", 2)]
    [InlineData("do { a--; } while (a > 0);", 2)]
    [InlineData("try { b++; } catch (InvalidOperationException) { } catch (ArgumentException) { }", 3)]
    [InlineData("try { b++; } finally { b--; }", 1)]
    [InlineData("b = o switch { int k => k, string => 1, _ => 0 };", 3)]
    [InlineData("var isNumber = o is int;", 1)]
    [InlineData("int Local(int x) => x > 0 ? x : -x; b = Local(a);", 2)]
    [InlineData("Func<int, int> f = x => x > 0 ? x : 0;", 2)]
    [InlineData("Action g = () => { if (a > 0) b++; };", 2)]
    public async Task EachBranchingConstructCountsOnce(string body, int complexity)
    {
        var result = await MeasureAsync(("Branches.cs", $$"""
            using System;
            class C
            {
                int M(int a, int b, int[] items, string? s, object o, (int, int)[] pairs)
                {
                    {{body}}
                    return b;
                }
            }
            """));
        var member = Assert.Single(Assert.Single(result.Types).Members);
        Assert.Equal(complexity, member.Complexity);
    }

    [Fact]
    public async Task ExecutableLinesAreLinesWhereAStatementStarts()
    {
        var result = await MeasureAsync(("Lines.cs", """
            class C
            {
                int M(int a)
                {
                    int b = 0;
                    if (a > 0)
                    {
                        b = a
                            + 1;
                    }
                    return b;
                }
            }
            """));
        var type = Assert.Single(result.Types);
        var member = Assert.Single(type.Members);
        // Statements start on lines 4, 5, 7 and 10; the blocks and the continued line 8 do not count. M spans lines 2 to 11.
        Assert.Equal((4, 10, 2), (member.ExecutableLines, member.SourceLines, member.Complexity));
        Assert.Equal((13, 0, 0), (type.SourceLines, type.ExecutableLines, type.Complexity));
        Assert.Equal(("M(int)", "Method", 3, 9), (member.Name, member.Kind, member.Line, member.Column));
        Assert.Equal(("", "C", "Class", 1, 7), (type.Namespace, type.Name, type.Kind, type.Line, type.Column));
    }

    [Fact]
    public async Task AnExpressionBodiedMemberIsOneLineAndItsTokensGiveTheHalsteadVolume()
    {
        var result = await MeasureAsync(("Twice.cs", "class C { int Twice(int a) => a * 2; }"));
        var member = Assert.Single(Assert.Single(result.Types).Members);
        Assert.Equal((1, 1, 1), (member.Complexity, member.ExecutableLines, member.SourceLines));
        // a, * and 2: three tokens, three distinct, so 3 log2 3.
        Assert.Equal(3 * Math.Log2(3), member.HalsteadVolume, 9);
        Assert.Equal(95, CodeMetricMath.MaintainabilityIndex(member.HalsteadVolume, member.Complexity, member.ExecutableLines));
    }

    [Fact]
    public async Task PropertiesCountEachAccessorAndInitializersBelongToTheType()
    {
        var result = await MeasureAsync(("Properties.cs", """
            using System;
            class P
            {
                private int _x;
                public int Auto { get; set; }
                public int Arrow => _x > 0 ? _x : 0;
                public int Full { get { return _x; } set { if (value > 0) _x = value; } }
                public int Init { get; init; } = 5;
                public int this[int i] => i;
                public event EventHandler Changed { add { } remove { } }
            }
            """));
        var type = Assert.Single(result.Types);
        Assert.Equal([("Auto", "Property", 2, 0), ("Arrow", "Property", 2, 1), ("Full", "Property", 3, 1), ("Init", "Property", 2, 0), ("this[int]", "Indexer", 1, 1), ("Changed", "Event", 2, 0)],
            type.Members.Select(member => (member.Name, member.Kind, member.Complexity, member.ExecutableLines)));
        // The initializer of Init is the type's own line; its value has no decision.
        Assert.Equal((0, 1), (type.Complexity, type.ExecutableLines));
        Assert.Equal(["System.EventHandler"], type.Members[^1].Coupling.Select(index => result.CoupledTypeNames[index]));
    }

    [Fact]
    public async Task FieldInitializersAddTheirDecisionsToTheType()
    {
        var result = await MeasureAsync(("Fields.cs", "class F { static int a = 1; int b = a > 0 ? 1 : 2, c; }"));
        var type = Assert.Single(result.Types);
        Assert.Empty(type.Members);
        Assert.Equal((1, 1), (type.Complexity, type.ExecutableLines));
    }

    [Fact]
    public async Task PartialTypesAcrossFilesAreOneTypeAtTheFirstDeclaration()
    {
        var result = await MeasureAsync(
            ("Order.cs", """
                namespace Shop;
                public partial class Order
                {
                    public void A() { if (true) { } }
                }
                """),
            ("Order.Saving.cs", """
                namespace Shop;
                public partial class Order
                {
                    public void B() { }

                }
                """));
        var type = Assert.Single(result.Types);
        Assert.Equal(("Shop", "Order", Path.Combine(Folder, "Order.cs"), 2), (type.Namespace, type.Name, type.Path, type.Line));
        // Lines 1 to 4 of the first file and 1 to 5 of the second.
        Assert.Equal(9, type.SourceLines);
        Assert.Equal([("A()", 2, "Order.cs"), ("B()", 1, "Order.Saving.cs")], type.Members.Select(member => (member.Name, member.Complexity, Path.GetFileName(member.Path))));
        Assert.Equal(2, result.FilesMeasured);
    }

    [Fact]
    public async Task NestedTypesAreRowsOfTheirOwnAndTheirLinesAreNotCountedTwice()
    {
        var result = await MeasureAsync(("Nested.cs", """
            namespace N;
            public class Outer
            {
                public void A() { }
                public class Inner
                {
                    public void B() { }
                }
            }
            """));
        Assert.Equal([("Outer", 4, "A()"), ("Outer.Inner", 4, "B()")],
            result.Types.Select(type => (type.Name, type.SourceLines, Assert.Single(type.Members).Name)));
    }

    [Fact]
    public async Task DepthOfInheritanceCountsClassesUpToObjectFrameworkTypesIncluded()
    {
        var result = await MeasureAsync(("Depth.cs", """
            using System.Collections.ObjectModel;
            class Plain { }
            static class Helpers { }
            class Numbers : Collection<int> { }
            class MoreNumbers : Numbers { }
            struct Point { }
            interface IShape { }
            enum Color { Red }
            delegate void Done();
            record Person(string Name);
            record struct Size(int Width);
            """));
        Assert.Equal([("Plain", "Class", (int?)1), ("Helpers", "Class", 1), ("Numbers", "Class", 2), ("MoreNumbers", "Class", 3), ("Point", "Struct", null),
                ("IShape", "Interface", null), ("Color", "Enum", null), ("Done", "Delegate", null), ("Person", "Record", 1), ("Size", "Record struct", null)],
            result.Types.Select(type => (type.Name, type.Kind, type.DepthOfInheritance)));
        Assert.All(result.Types, type => Assert.Empty(type.Members));
    }

    [Fact]
    public async Task CouplingCountsDistinctTypesButNotPrimitivesOrTheTypeItself()
    {
        var result = await MeasureAsync(("Coupling.cs", """
            using System;
            using System.Collections.Generic;
            using System.Text;
            namespace Shop;
            public class Widget { }
            public class Uses
            {
                public List<Widget> Make(StringBuilder builder, int count, string name, int? maybe)
                {
                    var uri = new Uri("http://example.invalid");
                    object o = name;
                    bool b = count > 0;
                    decimal d = 1m;
                    Helper();
                    return new List<Widget>();
                }
                private void Helper() { }
            }
            """));
        var uses = result.Types.Single(type => type.Name == "Uses");
        var make = uses.Members.Single(member => member.Name == "Make(StringBuilder, int, string, int?)");
        Assert.Equal(["Shop.Widget", "System.Collections.Generic.List<T>", "System.Text.StringBuilder", "System.Uri"],
            make.Coupling.Select(index => result.CoupledTypeNames[index]).Order(StringComparer.Ordinal));
        Assert.Empty(uses.Members.Single(member => member.Name == "Helper()").Coupling);
        Assert.Empty(uses.Coupling);
    }

    [Fact]
    public async Task GeneratedFilesAreLeftOut()
    {
        var result = await MeasureAsync(
            ("Real.cs", "class Real { void M() { } }"),
            ("MainWindow.g.cs", "class FromXaml { void M() { if (true) { } } }"),
            ("Settings.Designer.cs", "class FromDesigner { }"),
            ("Tool.cs", "// <auto-generated>\n// Made by a tool.\n// </auto-generated>\nclass FromTool { }"));
        Assert.Equal("Real", Assert.Single(result.Types).Name);
        Assert.Equal((1, 3), (result.FilesMeasured, result.GeneratedFilesSkipped));
    }

    [Fact]
    public async Task OneFileCanBeMeasuredAlone()
    {
        var result = await MeasureAsync(Path.Combine(Folder, "Second.cs"), ("First.cs", "class First { }"), ("Second.cs", "class Second { void M() { } }"));
        Assert.Equal("Second", Assert.Single(result.Types).Name);
        Assert.Equal(1, result.FilesMeasured);
    }

    [Fact]
    public async Task MemberNamesAreWrittenAsCSharpShowsThem()
    {
        var result = await MeasureAsync(("Names.cs", """
            class Money
            {
                public Money(int cents) { }
                ~Money() { }
                public static Money operator +(Money left, Money right) => left;
                public static implicit operator int(Money money) => 0;
                public T Convert<T>(ref int value, params string[] rest) => default!;
            }
            """));
        Assert.Equal([("Money(int)", "Constructor"), ("~Money()", "Destructor"), ("operator +(Money, Money)", "Operator"), ("implicit operator int(Money)", "Operator"),
                ("Convert<T>(ref int, params string[])", "Method")],
            Assert.Single(result.Types).Members.Select(member => (member.Name, member.Kind)));
    }

    [Fact]
    public async Task TopLevelStatementsAreTheEntryPointOfProgram()
    {
        var result = await MeasureProgramAsync(("Program.cs", """
            using System;                                   // 0
                                                            // 1
            var count = args.Length;                        // 2: a line
            if (count > 0)                                  // 3: a line, +1
                Console.WriteLine(Describe(count));         // 4: a line
            foreach (var argument in args)                  // 5: a line, +1
                Console.WriteLine(argument ?? "none");      // 6: a line, +1
                                                            // 7
            static string Describe(int value)               // 8: a local function is not a line of its own
            {                                               // 9
                return value > 1 ? "many" : "one";          // 10: a line, +1
            }                                               // 11
            """));
        var program = Assert.Single(result.Types);
        Assert.Equal(("", "Program", "Class", 1), (program.Namespace, program.Name, program.Kind, program.DepthOfInheritance));
        Assert.Equal((0, 0, 10), (program.Complexity, program.ExecutableLines, program.SourceLines));
        var entry = Assert.Single(program.Members);
        Assert.Equal(("<top-level statements>", "Method", 3, 1), (entry.Name, entry.Kind, entry.Line, entry.Column));
        Assert.Equal((5, 6, 10), (entry.Complexity, entry.ExecutableLines, entry.SourceLines));
        Assert.True(entry.HalsteadVolume > 0);
        Assert.Contains("System.Console", entry.Coupling.Select(index => result.CoupledTypeNames[index]));

        var tree = CodeMetricTree.Build(result);
        var member = tree.DescendantsAndSelf().Single(node => node.Level == CodeMetricLevel.Member);
        Assert.Equal((5, 6), (member.CyclomaticComplexity, member.ExecutableLines));
    }

    [Fact]
    public async Task AFileWithTopLevelStatementsAndTypesReportsBoth()
    {
        var result = await MeasureProgramAsync(
            ("Program.cs", """
                var greeter = new Greeter();
                if (args.Length > 0) greeter.Greet(args[0]);
                class Greeter
                {
                    public void Greet(string name) { if (name.Length > 0) System.Console.WriteLine(name); }
                }
                """),
            ("Program.Part.cs", "partial class Program { static int Twice(int value) => value * 2; }"));
        Assert.Equal(["Program", "Greeter"], result.Types.Select(type => type.Name));
        var program = result.Types[0];
        Assert.Equal([("<top-level statements>", 2), ("Twice(int)", 1)], program.Members.Select(member => (member.Name, member.Complexity)));
        Assert.Equal(2, program.Members[0].ExecutableLines);
        Assert.Equal(("Program.cs", 1), (Path.GetFileName(program.Path), program.Line));
        Assert.Equal(("Greet(string)", 2), (Assert.Single(result.Types[1].Members).Name, result.Types[1].Members[0].Complexity));
        Assert.Contains("Greeter", program.Members[0].Coupling.Select(index => result.CoupledTypeNames[index]));
    }

    private static Task<CodeMetricsResult> MeasureAsync(params (string Name, string Source)[] files) => MeasureAsync(null, files);

    private static Task<CodeMetricsResult> MeasureProgramAsync(params (string Name, string Source)[] files) => MeasureAsync(null, OutputKind.ConsoleApplication, files);

    private static Task<CodeMetricsResult> MeasureAsync(string? onlyFile, params (string Name, string Source)[] files) => MeasureAsync(onlyFile, OutputKind.DynamicallyLinkedLibrary, files);

    private static async Task<CodeMetricsResult> MeasureAsync(string? onlyFile, OutputKind kind, (string Name, string Source)[] files)
    {
        using var workspace = new AdhocWorkspace();
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), "Fixture", "Fixture", LanguageNames.CSharp,
            filePath: Path.Combine(Folder, "Fixture.csproj"),
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            compilationOptions: new CSharpCompilationOptions(kind, nullableContextOptions: NullableContextOptions.Enable),
            metadataReferences: PlatformReferences));
        foreach (var (name, source) in files)
        {
            var path = Path.Combine(Folder, name);
            workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(project.Id), name,
                loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source), VersionStamp.Create(), path)), filePath: path));
        }
        var compiled = workspace.CurrentSolution.GetProject(project.Id)!;
        var result = await CodeMetricCalculator.MeasureAsync(compiled, onlyFile, 7, CancellationToken.None);
        Assert.True(result.Accepted, result.Status);
        Assert.Equal((7, "Fixture"), (result.Generation, result.ProjectName));
        return result;
    }
}
