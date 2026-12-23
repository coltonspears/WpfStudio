using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace WpfStudio.Workspace.Tests;

/// <summary>What the compiler and a project's analyzers report about one file, which they work out at the same time.</summary>
public sealed class FileDiagnosticsTests
{
    // The compiler's error comes last in the file, so sorting by position would put the analyzer's findings first.
    private const string Source = "class First { }\nclass Second { }\nclass Third { int Value() => \"text\"; }\n";

    [Fact]
    public async Task TheCompilerComesFirstThenTheAnalyzersFindingsInTheSyntaxThenThoseInTheMeaning()
    {
        using var fixture = RoslynFixture.Create(Source, "class Elsewhere { int Value() => \"text\"; }");
        var expected = new[] { "CS0029", "ORD001", "ORD002", "ORD002", "ORD002" };
        // Whoever finishes first must not be reported first.
        for (var i = 0; i < 20; i++)
            Assert.Equal(expected, (await FileDiagnosticsAsync(fixture, new ClassAnalyzer(), CancellationToken.None)).Select(diagnostic => diagnostic.Id));
    }

    [Fact]
    public async Task AFileOfAProjectWithoutAnalyzersHasTheCompilersDiagnostics()
    {
        using var fixture = RoslynFixture.Create(Source);
        Assert.Equal(["CS0029"], (await FileDiagnosticsAsync(fixture, null, CancellationToken.None)).Select(diagnostic => diagnostic.Id));
    }

    [Fact]
    public async Task ARequestCancelledDuringAnAnalyzerEndsAsCancelled()
    {
        using var fixture = RoslynFixture.Create(Source);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FileDiagnosticsAsync(fixture, new ClassAnalyzer(cancel.Cancel), cancel.Token));
    }

    private static async Task<ImmutableArray<Diagnostic>> FileDiagnosticsAsync(RoslynFixture fixture, DiagnosticAnalyzer? analyzer, CancellationToken cancellationToken)
    {
        var project = fixture.Document.Project;
        if (analyzer is not null) project = project.AddAnalyzerReference(new AnalyzerImageReference([analyzer]));
        var compilation = (await project.GetCompilationAsync(CancellationToken.None))!;
        var semantic = (await project.GetDocument(fixture.Document.Id)!.GetSemanticModelAsync(CancellationToken.None))!;
        return await WorkspaceEngine.FileDiagnosticsAsync(project, compilation, semantic, cancellationToken);
    }

#pragma warning disable RS1036, RS1038, RS1041, RS2008 // Never packaged: the test hands it to the compiler itself.
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class ClassAnalyzer(Action? found = null) : DiagnosticAnalyzer
    {
        private static readonly DiagnosticDescriptor Syntax = new("ORD001", "Syntax", "The file was parsed", "Testing", DiagnosticSeverity.Warning, true);
        private static readonly DiagnosticDescriptor Meaning = new("ORD002", "Meaning", "The class {0} was bound", "Testing", DiagnosticSeverity.Warning, true);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Syntax, Meaning];

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSyntaxTreeAction(tree =>
            {
                found?.Invoke();
                tree.ReportDiagnostic(Diagnostic.Create(Syntax, tree.Tree.GetRoot(tree.CancellationToken).GetLocation()));
            });
            context.RegisterSyntaxNodeAction(node => node.ReportDiagnostic(Diagnostic.Create(Meaning, node.Node.GetLocation(), ((ClassDeclarationSyntax)node.Node).Identifier.Text)), SyntaxKind.ClassDeclaration);
        }
    }
#pragma warning restore RS1036, RS1038, RS1041, RS2008
}
