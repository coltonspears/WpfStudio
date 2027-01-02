using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Analyzers, fixes and refactorings that extensions add to every project.
/// </summary>
public sealed class ExtensionAnalyzerTests : IAsyncLifetime
{
    private const string Code = "public class lower\n{\n}\n";

    private const string Library = """
        using System.Collections.Immutable;
        using System.Threading.Tasks;
        using Microsoft.CodeAnalysis;
        using Microsoft.CodeAnalysis.CodeActions;
        using Microsoft.CodeAnalysis.CodeFixes;
        using Microsoft.CodeAnalysis.CodeRefactorings;
        using Microsoft.CodeAnalysis.Diagnostics;
        using Microsoft.CodeAnalysis.Text;

        [DiagnosticAnalyzer(LanguageNames.CSharp)]
        public sealed class CaseAnalyzer : DiagnosticAnalyzer
        {
            private static readonly DiagnosticDescriptor Rule = new("CASE1", "Case", "'{0}' starts small", "Naming", DiagnosticSeverity.Warning, true);

            public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

            public override void Initialize(AnalysisContext context)
            {
                context.EnableConcurrentExecution();
                context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
                context.RegisterSymbolAction(
                    symbol =>
                    {
                        if (char.IsLower(symbol.Symbol.Name[0]))
                        {
                            symbol.ReportDiagnostic(Diagnostic.Create(Rule, symbol.Symbol.Locations[0], symbol.Symbol.Name));
                        }
                    },
                    SymbolKind.NamedType);
            }
        }

        [ExportCodeFixProvider(LanguageNames.CSharp)]
        public sealed class CaseFix : CodeFixProvider
        {
            public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("CASE1");

            public override Task RegisterCodeFixesAsync(CodeFixContext context)
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        "Start it large",
                        async token =>
                        {
                            var text = await context.Document.GetTextAsync(token);

                            return context.Document.WithText(text.Replace(new TextSpan(context.Span.Start, 1), char.ToUpperInvariant(text[context.Span.Start]).ToString()));
                        },
                        "large"),
                    context.Diagnostics);

                return Task.CompletedTask;
            }
        }

        [ExportCodeRefactoringProvider(LanguageNames.CSharp)]
        public sealed class Note : CodeRefactoringProvider
        {
            public override Task ComputeRefactoringsAsync(CodeRefactoringContext context)
            {
                context.RegisterRefactoring(CodeAction.Create(
                    "Add a note",
                    async token => context.Document.WithText((await context.Document.GetTextAsync(token)).Replace(new TextSpan(0, 0), "// Note\n"))));

                return Task.CompletedTask;
            }
        }

        [Generator]
        public sealed class Extra : ISourceGenerator
        {
            public void Initialize(GeneratorInitializationContext context)
            {
            }

            public void Execute(GeneratorExecutionContext context) => context.AddSource("Extra", "public class FromGenerator { }");
        }
        """;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio.ExtensionAnalyzerTests", Guid.NewGuid().ToString("N"));

    private string File => Path.Combine(_directory, "Lower.cs");

    private string Analyzers => Path.Combine(_directory, "extension", "Naming.dll");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "extension"));
        await System.IO.File.WriteAllTextAsync(
            Path.Combine(_directory, "Project.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await System.IO.File.WriteAllTextAsync(File, Code);
        var references = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var emitted = CSharpCompilation
            .Create("Naming", [CSharpSyntaxTree.ParseText(Library)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .Emit(Analyzers);
        Assert.True(emitted.Success, string.Join("; ", emitted.Diagnostics));
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task AnalyzersComeAndGoWithoutANewLoad()
    {
        await using var client = new WorkspaceClient();
        await client.LoadAsync(new LoadWorkspaceRequest(Path.Combine(_directory, "Project.csproj")));
        Assert.DoesNotContain("CASE1", await ProblemsAsync(client, 1));
        var changes = 0;
        client.SemanticStateChanged += (_, _) => Interlocked.Increment(ref changes);

        await client.SetExtensionAnalyzersAsync(new ExtensionAnalyzersRequest([Analyzers]));
        Assert.Contains("CASE1", await ProblemsAsync(client, 2));
        Assert.True(changes > 0);

        await client.SetExtensionAnalyzersAsync(new ExtensionAnalyzersRequest([]));
        Assert.DoesNotContain("CASE1", await ProblemsAsync(client, 3));
    }

    [Fact]
    public async Task FixesAndRefactoringsAreOfferedAndApplied()
    {
        await using var client = new WorkspaceClient();
        await client.SetExtensionAnalyzersAsync(new ExtensionAnalyzersRequest([Analyzers, Path.Combine(_directory, "gone.dll")]));
        await client.LoadAsync(new LoadWorkspaceRequest(Path.Combine(_directory, "Project.csproj")));
        Assert.Contains("CASE1", await ProblemsAsync(client, 1));

        var start = Code.IndexOf("lower", StringComparison.Ordinal);
        var offered = await client.GetCodeActionsAsync(new CodeActionsRequest(File, start, 0, 1));
        Assert.Contains(offered.Actions, action => action.Title == "Add a note");
        var fix = Assert.Single(offered.Actions, action => action.Title == "Start it large");

        var edit = await client.ApplyCodeActionAsync(new ApplyCodeActionRequest(File, 1, fix.Id));
        Assert.Equal("L", Assert.Single(Assert.Single(edit.Documents).Edits).NewText);
    }

    [Fact]
    public async Task TheyStayAfterARestartAndTheirGeneratorsDoNotRun()
    {
        await using var client = new WorkspaceClient();
        await client.LoadAsync(new LoadWorkspaceRequest(Path.Combine(_directory, "Project.csproj")));
        await client.SetExtensionAnalyzersAsync(new ExtensionAnalyzersRequest([Analyzers]));

        await client.RestartAsync();
        var problems = await ProblemsAsync(client, 1, Code + "public class Uses : FromGenerator\n{\n}\n");

        Assert.Contains("CASE1", problems);
        Assert.Contains("CS0246", problems);
    }

    private async Task<IReadOnlyList<string>> ProblemsAsync(WorkspaceClient client, long version, string code = Code)
    {
        var result = await client.UpdateDocumentAsync(new UpdateDocumentRequest(File, code, version));

        return [.. result.Diagnostics.Select(problem => problem.Id)];
    }
}
