using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit.Abstractions;

namespace WpfStudio.Workspace.Tests;

public sealed class DiagnosticSuppressionTests(ITestOutputHelper output)
{
    [Fact]
    public async Task APragmaPairSurroundsTheLineAtItsIndentation()
    {
        const string source = "class C\n{\n    void M()\n    {\n        int x;\n    }\n}\n";
        using var fixture = RoslynFixture.Create(source);
        var span = await SpanOfAsync(fixture.Document, "CS0168");
        var after = await InSourceAsync(fixture.Document, "CS0168", span);
        Assert.Equal("class C\n{\n    void M()\n    {\n        #pragma warning disable CS0168\n        int x;\n        #pragma warning restore CS0168\n    }\n}\n", after);
        Assert.DoesNotContain(await DiagnosticsAsync(fixture.Document, after), d => d.Id == "CS0168");
    }

    [Fact]
    public async Task AMultiLineSpanIsSurroundedWholeAndCRLFIsKept()
    {
        const string source = "class C\r\n{\r\n    int M() =>\r\n        1 +\r\n        2;\r\n}";
        using var fixture = RoslynFixture.Create(source);
        var start = source.IndexOf("int M", StringComparison.Ordinal);
        var after = await InSourceAsync(fixture.Document, "X1", TextSpan.FromBounds(start, source.IndexOf("2;", StringComparison.Ordinal) + 2));
        Assert.Equal("class C\r\n{\r\n    #pragma warning disable X1\r\n    int M() =>\r\n        1 +\r\n        2;\r\n    #pragma warning restore X1\r\n}", after);
    }

    [Fact]
    public async Task TheLastLineOfAFileWithoutALineBreakIsFollowedByTheRestore()
    {
        using var fixture = RoslynFixture.Create("class C { }");
        var after = await InSourceAsync(fixture.Document, "X1", new TextSpan(6, 1));
        Assert.Equal($"#pragma warning disable X1{Environment.NewLine}class C {{ }}{Environment.NewLine}#pragma warning restore X1", after);
    }

    [Fact]
    public async Task AProblemInsideAMultiLineStringIsSurroundedOutsideTheString()
    {
        const string source = "class C\n{\n    string S = @\"one\n two\n three\";\n}\n";
        using var fixture = RoslynFixture.Create(source);
        var after = await InSourceAsync(fixture.Document, "X1", new TextSpan(source.IndexOf("two", StringComparison.Ordinal), 3));
        Assert.Equal("class C\n{\n    #pragma warning disable X1\n    string S = @\"one\n two\n three\";\n    #pragma warning restore X1\n}\n", after);
    }

    [Fact]
    public async Task AProblemInADocumentationCommentKeepsTheCommentWholeAndOnItsMember()
    {
        const string source = "/// <summary>A class.</summary>\npublic class C\n{\n    /// <summary>\n    /// a & b\n    /// </summary>\n    public void M() { }\n}\n";
        using var fixture = RoslynFixture.Create(source);
        var document = Diagnose(fixture.Document);
        var span = await SpanOfAsync(document, "CS1570");
        var after = await InSourceAsync(document, "CS1570", span);
        output.WriteLine(after);
        Assert.Equal("/// <summary>A class.</summary>\npublic class C\n{\n    #pragma warning disable CS1570\n    /// <summary>\n    /// a & b\n    /// </summary>\n    #pragma warning restore CS1570\n    public void M() { }\n}\n", after);
        var diagnostics = await DiagnosticsAsync(document, after);
        Assert.DoesNotContain(diagnostics, d => d.Id is "CS1570" or "CS1587" or "CS1591");
        var compilation = (await document.WithText(SourceText.From(after)).Project.GetCompilationAsync())!;
        Assert.False(string.IsNullOrEmpty(compilation.GetTypeByMetadataName("C")!.GetMembers("M").Single().GetDocumentationCommentXml()));
    }

    [Theory]
    [InlineData("namespace N { class Outer { class Inner { void M$$(int a) { } } } }", "member", "~M:N.Outer.Inner.M(System.Int32)")]
    [InlineData("namespace N { class Outer { class In$$ner { } } }", "type", "~T:N.Outer.Inner")]
    [InlineData("class C { int a, $$b; }", "member", "~F:C.b")]
    [InlineData("class C { int P { get { return 1$$; } } }", "member", "~P:C.P")]
    [InlineData("class C { void M() { void Local() { int x$$ = 1; } } }", "member", "~M:C.M")]
    [InlineData("namespace N.Deep { class G<T> { void M$$<U>(T t, U u) { } } }", "member", "~M:N.Deep.G`1.M``1(`0,``0)")]
    public async Task TheSuppressionFileNamesTheMemberOrTypeThatHoldsTheProblem(string source, string scope, string target)
    {
        using var fixture = RoslynFixture.Create(source);
        var change = await DiagnosticSuppression.InSuppressionFileAsync(fixture.Document, "TST001", "Testing", "Test rule", new TextSpan(fixture.Position, 0), "/p/GlobalSuppressions.cs", null, CancellationToken.None);
        var text = change.After.ToString();
        output.WriteLine(text);
        Assert.Null(change.Before);
        Assert.Contains("using System.Diagnostics.CodeAnalysis;", text);
        Assert.Contains($"[assembly: SuppressMessage(\"Testing\", \"TST001:Test rule\", Justification = \"<Pending>\", Scope = \"{scope}\", Target = \"{target}\")]", text);
    }

    [Fact]
    public async Task APartialTypeIsNamedOnceForAllItsParts()
    {
        using var fixture = RoslynFixture.Create("partial class P { void A() { } }", "partial class P$$ { void B() { } }");
        var change = await DiagnosticSuppression.InSuppressionFileAsync(fixture.Document, "TST001", "Testing", "Test rule", new TextSpan(fixture.Position, 0), "/p/GlobalSuppressions.cs", null, CancellationToken.None);
        Assert.Contains("Scope = \"type\", Target = \"~T:P\"", change.After.ToString());
    }

    [Fact]
    public async Task TheWrittenAttributeSuppressesTheRuleForThatMemberOnly()
    {
        const string source = "namespace N\n{\n    partial class Outer\n    {\n        class Inner\n        {\n            void Quiet() { }\n            void Loud() { }\n        }\n    }\n}\n";
        using var fixture = RoslynFixture.Create(source, "namespace N { partial class Outer { void Other() { } } }");
        var position = source.IndexOf("Quiet", StringComparison.Ordinal);
        var change = await DiagnosticSuppression.InSuppressionFileAsync(fixture.Document, MethodNames.Id, "Testing", "Method", new TextSpan(position, 5), "/p/GlobalSuppressions.cs", null, CancellationToken.None);
        var project = fixture.Document.Project.AddDocument("GlobalSuppressions.cs", change.After, filePath: "/p/GlobalSuppressions.cs").Project;
        var compilation = (await project.GetCompilationAsync())!;
        var reported = await compilation.WithAnalyzers([new MethodNames()]).GetAnalyzerDiagnosticsAsync();
        Assert.Equal(["Loud", "Other"], reported.Select(d => d.GetMessage()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AnExistingSuppressionFileIsAppendedToAndARepeatIsRefused()
    {
        using var fixture = RoslynFixture.Create("class C { void M$$() { } }");
        var existing = SourceText.From("// mine\r\n[assembly: System.CLSCompliant(false)]");
        var span = new TextSpan(fixture.Position, 0);
        var change = await DiagnosticSuppression.InSuppressionFileAsync(fixture.Document, "TST001", "Testing", "Test rule", span, "/p/GlobalSuppressions.cs", existing, CancellationToken.None);
        var text = change.After.ToString();
        Assert.Equal("// mine\r\n[assembly: System.CLSCompliant(false)]\r\n[assembly: System.Diagnostics.CodeAnalysis.SuppressMessage(\"Testing\", \"TST001:Test rule\", Justification = \"<Pending>\", Scope = \"member\", Target = \"~M:C.M\")]\r\n", text);
        Assert.Same(existing, change.Before);
        await Assert.ThrowsAsync<InvalidOperationException>(() => DiagnosticSuppression.InSuppressionFileAsync(fixture.Document, "TST001", "Testing", "Test rule", span, "/p/GlobalSuppressions.cs", change.After, CancellationToken.None));
    }

    [Fact]
    public async Task AProblemOutsideAnyDeclarationCannotGoInTheSuppressionFile()
    {
        using var fixture = RoslynFixture.Create("using Sys$$tem;\nclass C { }");
        await Assert.ThrowsAsync<InvalidOperationException>(() => DiagnosticSuppression.InSuppressionFileAsync(fixture.Document, "IDE0005", "Style", "Using", new TextSpan(fixture.Position, 0), "/p/GlobalSuppressions.cs", null, CancellationToken.None));
    }

    [Fact]
    public void AStaleSpanFallsBackToTheReportedLineAndColumn()
    {
        var text = SourceText.From("a\nbcd\nef");
        Assert.Equal(new TextSpan(3, 2), DiagnosticSuppression.Locate(text, 3, 2, 2, 2));
        Assert.Equal(new TextSpan(4, 0), DiagnosticSuppression.Locate(text, 0, 0, 2, 3));
        Assert.Equal(new TextSpan(6, 0), DiagnosticSuppression.Locate(text, 40, 2, 3, 1));
        Assert.Throws<InvalidOperationException>(() => DiagnosticSuppression.Locate(text, 0, 0, 9, 1));
    }

    [Fact]
    public async Task AProblemAfterALineDirectiveIsFoundByItsMappedLine()
    {
        // The problem is reported on line 100, which the file does not have; its span is the physical one.
        const string source = "class C\n{\n#line 100\n    void M() { int x; }\n}\n";
        using var fixture = RoslynFixture.Create(source);
        var tree = (await fixture.Document.GetSyntaxTreeAsync())!;
        var text = await fixture.Document.GetTextAsync();
        var span = await SpanOfAsync(fixture.Document, "CS0168");
        var reported = tree.GetMappedLineSpan(span).StartLinePosition;
        Assert.Equal(99, reported.Line);
        Assert.Equal(span, DiagnosticSuppression.Locate(text, span.Start, span.Length, reported.Line + 1, reported.Character + 1, tree));
        // A build reports no span: the one physical line that maps to line 100 is found.
        var located = DiagnosticSuppression.Locate(text, 0, 0, reported.Line + 1, reported.Character + 1, tree);
        Assert.Equal(span.Start, located.Start);
        Assert.Equal("class C\n{\n#line 100\n    #pragma warning disable CS0168\n    void M() { int x; }\n    #pragma warning restore CS0168\n}\n", await InSourceAsync(fixture.Document, "CS0168", located));
    }

    [Fact]
    public async Task AMappedLineThatSeveralLinesShareIsRefusedRatherThanGuessed()
    {
        // Line 4 holds the problem but is reported as line 2, which is also the physical line holding the brace.
        const string source = "class C\n{\n#line 2\n    void M() { int x; }\n}\n";
        using var fixture = RoslynFixture.Create(source);
        var tree = (await fixture.Document.GetSyntaxTreeAsync())!;
        var text = await fixture.Document.GetTextAsync();
        var span = await SpanOfAsync(fixture.Document, "CS0168");
        Assert.Equal(1, tree.GetMappedLineSpan(span).StartLinePosition.Line);
        Assert.Equal(span, DiagnosticSuppression.Locate(text, span.Start, span.Length, 2, 20, tree));
        Assert.Throws<InvalidOperationException>(() => DiagnosticSuppression.Locate(text, 0, 0, 2, 20, tree));
        Assert.Throws<InvalidOperationException>(() => DiagnosticSuppression.Locate(text, 999, 1, 2, 20, tree));
    }

    private static Document Diagnose(Document document) =>
        document.Project.WithParseOptions(((CSharpParseOptions)document.Project.ParseOptions!).WithDocumentationMode(DocumentationMode.Diagnose)).GetDocument(document.Id)!;

    private static async Task<TextSpan> SpanOfAsync(Document document, string id)
    {
        var model = (await document.GetSemanticModelAsync())!;
        return model.GetDiagnostics().Concat(model.SyntaxTree.GetDiagnostics()).First(d => d.Id == id).Location.SourceSpan;
    }

    private static async Task<string> InSourceAsync(Document document, string id, TextSpan span) =>
        (await DiagnosticSuppression.InSourceAsync(document, id, span, CancellationToken.None)).After.ToString();

    private static async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync(Document document, string text)
    {
        var compilation = (await document.WithText(SourceText.From(text)).Project.GetCompilationAsync())!;
        return compilation.GetDiagnostics();
    }

    // The rules for shipped analyzers (where they live, release tracking) do not apply to one that only a test runs.
#pragma warning disable RS1036, RS1038, RS1041, RS2008
    /// <summary>Reports every method by name, so a test can see which ones a suppression reaches.</summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class MethodNames : DiagnosticAnalyzer
    {
        public const string Id = "TST001";
        private static readonly DiagnosticDescriptor Rule = new(Id, "Method", "{0}", "Testing", DiagnosticSeverity.Warning, isEnabledByDefault: true);
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSymbolAction(symbol =>
            {
                if (symbol.Symbol is IMethodSymbol { MethodKind: MethodKind.Ordinary, IsImplicitlyDeclared: false })
                    symbol.ReportDiagnostic(Diagnostic.Create(Rule, symbol.Symbol.Locations[0], symbol.Symbol.Name));
            }, SymbolKind.Method);
        }
    }
#pragma warning restore RS1036, RS1038, RS1041, RS2008
}
