using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

public sealed class ChangeSignatureTests
{
    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static ChangeSignatureParameterEdit Keep(int original, string name) => new(original, name);

    [Fact]
    public async Task DescribeListsTheParametersAndCountsTheCalls()
    {
        using var fixture = RoslynFixture.Create("class C { /// <summary>S</summary>\n public void $$Save(int id, ref string name, params object[] rest) { } void Use() { var n = \"\"; Save(1, ref n); Save(2, ref n, 3, 4); } }");
        var info = await ChangeSignature.DescribeAsync(fixture.Document, fixture.Position, 7);
        Assert.Equal("Method", info.Kind);
        Assert.Equal("public void Save", info.Prefix);
        Assert.Equal(["id", "name", "rest"], info.Parameters.Select(parameter => parameter.Name));
        Assert.Equal("ref", info.Parameters[1].Modifiers);
        Assert.True(info.Parameters[2].IsParams);
        Assert.Equal(2, info.CallSites);
        Assert.Contains("int", info.TypeNames);
        Assert.Equal(7, info.Version);
    }

    [Fact]
    public async Task ReorderRewritesPositionalAndNamedCalls()
    {
        var (text, outcome) = await ApplyAsync("class C { void $$M(int a, string b) { } void Use() { M(1, \"x\"); M(b: \"y\", a: 2); M(3, b: \"z\"); } }",
            Keep(1, "b"), Keep(0, "a"));
        Assert.Contains("void M(string b, int a)", text);
        Assert.Contains("M(\"x\", 1);", text);
        Assert.Contains("M(b: \"y\", a: 2);", text);
        Assert.Contains("M(b: \"z\", 3);", text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task RemovingAnUnusedParameterDropsItsArgumentsAndFlagsSideEffects()
    {
        var (text, outcome) = await ApplyAsync("class C { int Side() => 1; void $$M(int a, int b) { System.Console.WriteLine(a); } void Use() { M(1, 2); M(3, Side()); } }",
            Keep(0, "a"));
        Assert.Contains("void M(int a)", text);
        Assert.Contains("M(1);", text);
        Assert.Contains("M(3);", text);
        Assert.Contains(outcome.Warnings, warning => warning.Contains("side effects", StringComparison.Ordinal) && warning.Contains("Source0.cs(1)", StringComparison.Ordinal));
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task RemovingAParameterTheBodyUsesIsRefused()
    {
        using var fixture = RoslynFixture.Create("class C { void $$M(int a, int b) { System.Console.WriteLine(b); } }");
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(0, "a")]));
        Assert.Contains("'b' is still used", problem.Message);
    }

    [Fact]
    public async Task AddingAParameterWritesItsValueAtEveryCall()
    {
        var (text, outcome) = await ApplyAsync("class C { void $$M(int a) { } void Use() { M(1); M(a: 2); } }",
            Keep(0, "a"), new ChangeSignatureParameterEdit(null, "flag", "bool", CallSiteValue: "true"), new ChangeSignatureParameterEdit(null, "label", "string", CallSiteValue: "\"x\"", Named: true));
        Assert.Contains("void M(int a, bool flag, string label)", text);
        Assert.Contains("M(1, true, label: \"x\");", text);
        Assert.True(text.Contains("M(a: 2, flag: true, label: \"x\");", StringComparison.Ordinal), text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task AnAddedParameterWithADefaultValueLeavesCallsAlone()
    {
        var (text, outcome) = await ApplyAsync("class C { void $$M(int a) { } void Use() { M(1); } }",
            Keep(0, "a"), new ChangeSignatureParameterEdit(null, "retries", "int", DefaultValue: "3"));
        Assert.Contains("void M(int a, int retries = 3)", text);
        Assert.Contains("M(1);", text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task ParamsArgumentsGivenOneByOneStayLast()
    {
        var (text, outcome) = await ApplyAsync("class C { void $$M(int a, params int[] rest) { } void Use() { M(1, 2, 3); M(4); M(5, new[] { 6 }); } }",
            Keep(0, "a"), new ChangeSignatureParameterEdit(null, "s", "string", CallSiteValue: "\"x\""), Keep(1, "rest"));
        Assert.Contains("void M(int a, string s, params int[] rest)", text);
        Assert.Contains("M(1, \"x\", 2, 3);", text);
        Assert.Contains("M(4, \"x\");", text);
        Assert.Contains("M(5, \"x\", new[] { 6 });", text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task ParamsElementsAfterAnOmittedArgumentBecomeANamedArray()
    {
        var (text, outcome) = await ApplyAsync("class C { void $$M(int a, int b = 0, params int[] rest) { } void Use() { M(1, 2, 3, 4); } }",
            Keep(1, "b"), Keep(2, "rest"));
        Assert.Contains("void M(int b = 0, params int[] rest)", text);
        Assert.Contains("M(2, 3, 4);", text);
        AssertNoNewErrors(outcome);
        var (dropped, _) = await ApplyAsync("class C { void $$M(int a, int b = 0, params int[] rest) { } void Use() { M(1, 2, 3, 4); } }",
            Keep(0, "a"), new ChangeSignatureParameterEdit(null, "c", "int", DefaultValue: "1"), Keep(2, "rest"));
        Assert.True(dropped.Contains("M(1, rest: new int[] { 3, 4 });", StringComparison.Ordinal), dropped);
    }

    [Fact]
    public async Task OptionalParametersKeepTheirOrderRulesAndOmittedArgumentsStayOmitted()
    {
        using var fixture = RoslynFixture.Create("class C { void $$M(int a, int b = 5) { } }");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(1, "b"), Keep(0, "a")]));
        var (text, outcome) = await ApplyAsync("class C { void $$M(int a, int b = 1, int c = 2) { } void Use() { M(1); M(1, 2); M(1, c: 3); } }",
            Keep(0, "a"), Keep(2, "d"));
        Assert.Contains("void M(int a, int d = 2)", text);
        Assert.Contains("M(1);", text);
        Assert.Contains("M(1, d: 3);", text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task ExtensionMethodsChangeInBothCallForms()
    {
        var (text, outcome) = await ApplyAsync("static class E { public static int $$Scale(this int x, int y, int z) => x * y - z; } class U { int Use() => 5.Scale(2, 3) + E.Scale(5, 2, 3); }",
            Keep(0, "x"), Keep(2, "z"), Keep(1, "y"));
        Assert.Contains("Scale(this int x, int z, int y)", text);
        Assert.Contains("5.Scale(3, 2)", text);
        Assert.Contains("E.Scale(5, 3, 2)", text);
        AssertNoNewErrors(outcome);
        using var fixture = RoslynFixture.Create("static class E { public static int $$Scale(this int x, int y) => x * y; }");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(1, "y"), Keep(0, "x")]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(1, "y")]));
    }

    [Fact]
    public async Task InterfacesImplementationsAndOverridesChangeTogetherAcrossProjects()
    {
        using var workspace = new AdhocWorkspace();
        var library = AddProject(workspace, "Library", [],
            "public interface IShape { double Area(double scale, int precision); }\npublic abstract class Shape : IShape { public abstract double Area(double scale, int precision); }");
        const string appSource = "class Square : Shape { public override double $$Area(double scale, int precision) => scale * precision; }\n"
            + "class Circle : IShape { double IShape.Area(double scale, int precision) => scale; }\n"
            + "class Use { double U(IShape s, Square q, Shape b) => s.Area(1.0, 2) + q.Area(3.0, 4) + b.Area(5.0, 6); }";
        var app = AddProject(workspace, "App", [library.Id], appSource);
        var document = workspace.CurrentSolution.GetProject(app.Id)!.Documents.Single();
        var position = appSource.IndexOf("$$", StringComparison.Ordinal);
        var info = await ChangeSignature.DescribeAsync(document, position, 1);
        Assert.Equal(3, info.RelatedMembers.Count);
        var outcome = await ChangeSignature.ApplyAsync(document, position, [Keep(1, "digits"), Keep(0, "scale")]);
        var libraryText = await TextOf(outcome.Solution, library.Id);
        var appText = await TextOf(outcome.Solution, app.Id);
        Assert.Contains("double Area(int digits, double scale);", libraryText);
        Assert.Contains("public abstract double Area(int digits, double scale);", libraryText);
        Assert.Contains("public override double Area(int digits, double scale) => scale * digits;", appText);
        Assert.Contains("double IShape.Area(int digits, double scale) => scale;", appText);
        Assert.Contains("s.Area(2, 1.0) + q.Area(4, 3.0) + b.Area(6, 5.0)", appText);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task ConstructorsChangeWithTheirThisAndBaseInitializersAndCreations()
    {
        var (text, outcome) = await ApplyAsync("class A { public $$A(int x, string y) { } public A() : this(1, \"a\") { } }\nclass B : A { public B() : base(2, \"b\") { } }\nclass U { A Make() => new A(3, \"c\"); A Other() => new(4, \"d\"); }",
            Keep(1, "y"), Keep(0, "x"));
        Assert.Contains("public A(string y, int x)", text);
        Assert.Contains(": this(\"a\", 1)", text);
        Assert.Contains(": base(\"b\", 2)", text);
        Assert.Contains("new A(\"c\", 3)", text);
        Assert.Contains("new(\"d\", 4)", text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task PrimaryConstructorsAreRefused()
    {
        using var record = RoslynFixture.Create("record $$Point(int X, int Y);");
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.DescribeAsync(record.Document, record.Position, 1));
        Assert.Contains("record", problem.Message);
        using var type = RoslynFixture.Create("class $$Service(int port) { int Port => port; }");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.DescribeAsync(type.Document, type.Position, 1));
    }

    [Fact]
    public async Task DelegatesChangeTheirInvocationsAndListLambdasForReview()
    {
        var (text, outcome) = await ApplyAsync("delegate void $$Report(int code, string text);\nclass U { void Use() { Report r = (c, t) => { }; r(1, \"x\"); r.Invoke(2, \"y\"); r?.Invoke(3, \"z\"); } }",
            Keep(1, "text"), Keep(0, "code"));
        Assert.Contains("delegate void Report(string text, int code);", text);
        Assert.Contains("r(\"x\", 1);", text);
        Assert.Contains("r.Invoke(\"y\", 2);", text);
        Assert.Contains("r?.Invoke(\"z\", 3);", text);
        Assert.Contains(outcome.Warnings, warning => warning.Contains("lambda", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DocumentationTagsAndCrefsFollowTheParameters()
    {
        var (text, outcome) = await ApplyAsync("class C\n{\n    /// <summary>Uses <paramref name=\"a\"/>.</summary>\n    /// <param name=\"a\">First.</param>\n    /// <param name=\"b\">Second.</param>\n    /// <param name=\"c\">Third.</param>\n    void $$M(int a, string b, bool c) { }\n    /// <see cref=\"M(int, string, bool)\"/>\n    void N() => M(1, \"\", true);\n}",
            Keep(1, "b"), Keep(0, "first"), new ChangeSignatureParameterEdit(null, "d", "System.Collections.Generic.List<int>", CallSiteValue: "null"));
        Assert.Contains("/// <summary>Uses <paramref name=\"first\"/>.</summary>\n    /// <param name=\"b\">Second.</param>\n    /// <param name=\"first\">First.</param>\n    /// <param name=\"d\"></param>\n    void M(string b, int first, System.Collections.Generic.List<int> d)", text);
        Assert.DoesNotContain("Third", text);
        Assert.True(text.Contains("<see cref=\"M(string, int, System.Collections.Generic.List{int})\"/>", StringComparison.Ordinal), text);
        Assert.Contains("M(\"\", 1, null)", text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task GenericMethodsKeepTheirTypeArguments()
    {
        var (text, outcome) = await ApplyAsync("class C { T $$Pick<T>(T a, T b, bool first) => first ? a : b; void Use() { Pick(1, 2, true); Pick<string>(\"a\", \"b\", false); } }",
            Keep(2, "first"), Keep(0, "a"), Keep(1, "b"));
        Assert.Contains("T Pick<T>(bool first, T a, T b)", text);
        Assert.Contains("Pick(true, 1, 2);", text);
        Assert.Contains("Pick<string>(false, \"a\", \"b\");", text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task RenamingAParameterRenamesItsUsesAndNamedArguments()
    {
        var (text, outcome) = await ApplyAsync("class C { int $$M(int a) => a + nameof(a).Length; int Use() => M(a: 1) + M(2); }", Keep(0, "value"));
        Assert.Contains("int M(int value) => value + nameof(value).Length;", text);
        Assert.Contains("M(value: 1) + M(2)", text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task LocalFunctionsAndIndexersChange()
    {
        var (local, localOutcome) = await ApplyAsync("class C { int Outer() { int $$Local(int a, int b) => a - b; return Local(1, 2); } }", Keep(1, "b"), Keep(0, "a"));
        Assert.Contains("int Local(int b, int a) => a - b;", local);
        Assert.Contains("return Local(2, 1);", local);
        AssertNoNewErrors(localOutcome);
        var (indexer, indexerOutcome) = await ApplyAsync("class Grid { public int this$$[int row, int column] => row * 10 + column; int Use() => this[1, 2] + new Grid()[3, 4]; }", Keep(1, "column"), Keep(0, "row"));
        Assert.Contains("public int this[int column, int row] => row * 10 + column;", indexer);
        Assert.Contains("this[2, 1] + new Grid()[4, 3]", indexer);
        AssertNoNewErrors(indexerOutcome);
    }

    [Fact]
    public async Task MethodGroupsAreListedForReviewAndNameofIsLeftAlone()
    {
        var (text, outcome) = await ApplyAsync("using System; class C { int $$M(int a, int b) => a - b; void Use() { Func<int, int, int> f = M; var n = nameof(M); } }", Keep(1, "b"), Keep(0, "a"));
        Assert.Contains("Func<int, int, int> f = M;", text);
        Assert.Contains("nameof(M)", text);
        Assert.Contains(outcome.Warnings, warning => warning.StartsWith("Review by hand", StringComparison.Ordinal) && warning.Contains("method group", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheCaretOnACallFindsTheCalledMember()
    {
        using var fixture = RoslynFixture.Create("class C { void M(int a, int b) { } void Use() { M(1, $$2); } }");
        var info = await ChangeSignature.DescribeAsync(fixture.Document, fixture.Position, 1);
        Assert.Equal("M", info.Name);
    }

    [Fact]
    public async Task InvalidInputIsRefusedWithAReason()
    {
        using var fixture = RoslynFixture.Create("class C { void $$M(int a) { } }");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(0, "a")]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(0, "class")]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(0, "a"), new(null, "a", "int", CallSiteValue: "1")]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(0, "a"), new(null, "b", "int[", CallSiteValue: "1")]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(0, "a"), new(null, "b", "int")]));
    }

    [Fact]
    public async Task CancellationStopsTheChange()
    {
        using var fixture = RoslynFixture.Create("class C { void $$M(int a, int b) { } void Use() { M(1, 2); } }");
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(1, "b"), Keep(0, "a")], cancel.Token));
    }

    [Fact]
    public async Task NamedArgumentsTakeTheNamesOfTheMemberTheCallBindsTo()
    {
        // The implementation names its parameters the other way round from the interface it implements.
        var (text, outcome) = await ApplyAsync("interface I { int $$M(int x, int y); }\nclass C : I { public int M(int y, int x) => y - x; }\nclass U { int Use(C c, I i) => c.M(y: 1, x: 2) + i.M(y: 3, x: 4); }",
            Keep(1, "y"), Keep(0, "x"));
        Assert.Contains("interface I { int M(int y, int x); }", text);
        Assert.Contains("public int M(int x, int y) => y - x;", text);
        // c.M binds to C.M, whose first parameter was y: y must still get 1.
        Assert.True(text.Contains("c.M(x: 2, y: 1)", StringComparison.Ordinal), text);
        Assert.True(text.Contains("i.M(y: 3, x: 4)", StringComparison.Ordinal), text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task DelegateCallsAreFoundWhereTheDelegateTypeIsNotNamed()
    {
        using var fixture = RoslynFixture.Create(
            "public delegate int $$Op(int a, int b);\npublic static class Factory { public static Op Create() => (a, b) => a - b; }\npublic static class Runner { public static int Run(System.Func<Op, int> f) => f(Factory.Create()); }\npublic class Holder { public Op Field = Factory.Create(); }",
            "class U { int Use(Holder h) { var made = Factory.Create(); return Factory.Create()(1, 2) + made(3, 4) + Runner.Run(op => op(5, 6)) + h.Field(7, 8); } }");
        var outcome = await ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(1, "b"), Keep(0, "a")]);
        var use = outcome.Solution.Projects.Single().Documents.Single(document => document.Name == "Source1.cs");
        var text = (await use.GetTextAsync()).ToString();
        Assert.True(text.Contains("Factory.Create()(2, 1) + made(4, 3) + Runner.Run(op => op(6, 5)) + h.Field(8, 7)", StringComparison.Ordinal), text);
        AssertNoNewErrors(outcome);
    }

    [Fact]
    public async Task RenamingToANameTheBodyAlreadyUsesIsRefused()
    {
        using var fixture = RoslynFixture.Create("class C { int value; int $$M(int a) => a + value; int Use() => M(1); }");
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(0, "value")]));
        Assert.Contains("'value'", problem.Message);
        var added = await Assert.ThrowsAsync<InvalidOperationException>(() => ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, [Keep(0, "a"), new(null, "value", "int", CallSiteValue: "0")]));
        Assert.Contains("'value'", added.Message);
    }

    private static async Task<(string Text, SignatureChangeOutcome Outcome)> ApplyAsync(string source, params ChangeSignatureParameterEdit[] parameters)
    {
        using var fixture = RoslynFixture.Create(source);
        var outcome = await ChangeSignature.ApplyAsync(fixture.Document, fixture.Position, parameters);
        var text = (await outcome.Solution.GetDocument(fixture.Document.Id)!.GetTextAsync()).ToString();
        return (text, outcome);
    }

    private static void AssertNoNewErrors(SignatureChangeOutcome outcome) =>
        Assert.DoesNotContain(outcome.Warnings, warning => warning.Contains("new error", StringComparison.Ordinal));

    private static Project AddProject(AdhocWorkspace workspace, string name, IReadOnlyList<ProjectId> references, string source)
    {
        var id = ProjectId.CreateNewId();
        var project = workspace.AddProject(ProjectInfo.Create(id, VersionStamp.Create(), name, name, LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary), parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            metadataReferences: PlatformReferences, projectReferences: references.Select(reference => new ProjectReference(reference))));
        var path = Path.Combine(Path.GetTempPath(), "WpfStudio.ChangeSignature", name, name + ".cs");
        workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(id), name + ".cs",
            loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source.Replace("$$", "", StringComparison.Ordinal)), VersionStamp.Create(), path)), filePath: path));
        return workspace.CurrentSolution.GetProject(id)!;
    }

    private static async Task<string> TextOf(Solution solution, ProjectId project) =>
        (await solution.GetProject(project)!.Documents.Single().GetTextAsync()).ToString();
}
