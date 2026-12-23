using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Edits made while the worker works out a file's diagnostics, against a real project. Its analyzer, compiled here, keeps that file's
/// analysis from ending until a test lets it.
/// </summary>
public sealed class DocumentAnalysisTests : IAsyncLifetime
{
    private const string Watched = "public static class Watched { public static int Run(Other other) => other.Value(); }\n";
    private const string Other = "public class Other\n{\n    public int Value() { return 1; }\n}\n";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-DocumentAnalysis-" + Guid.NewGuid().ToString("N"));
    private string WatchedPath => Path.Combine(_directory, "Watched.cs");
    private string OtherPath => Path.Combine(_directory, "Other.cs");
    private string Hold => Path.Combine(_directory, "analyzer", "hold");
    private string Started => Path.Combine(_directory, "analyzer", "started");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Hold)!);
        await File.WriteAllTextAsync(Path.Combine(_directory, "Project.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableNETAnalyzers>false</EnableNETAnalyzers></PropertyGroup><ItemGroup><Analyzer Include=\"analyzer\\Gate.dll\" /></ItemGroup></Project>");
        await File.WriteAllTextAsync(WatchedPath, Watched);
        await File.WriteAllTextAsync(OtherPath, Other);
        BuildAnalyzer();
        using var restore = Process.Start(new ProcessStartInfo("dotnet", "restore Project.csproj --nologo -v q") { WorkingDirectory = _directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await restore.WaitForExitAsync();
        Assert.Equal(0, restore.ExitCode);
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
        return Task.CompletedTask;
    }

    private void BuildAnalyzer()
    {
        var source = $$"""
            using System.Collections.Immutable;
            using System.IO;
            using System.Threading;
            using Microsoft.CodeAnalysis;
            using Microsoft.CodeAnalysis.Diagnostics;

            [DiagnosticAnalyzer(LanguageNames.CSharp)]
            public sealed class Gate : DiagnosticAnalyzer
            {
                private static readonly DiagnosticDescriptor Rule = new("GATE1", "Gate", "The file was analyzed", "Testing", DiagnosticSeverity.Warning, true);
                public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);
                public override void Initialize(AnalysisContext context)
                {
                    context.EnableConcurrentExecution();
                    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
                    context.RegisterSyntaxTreeAction(tree =>
                    {
                        if (Path.GetFileName(tree.Tree.FilePath) != "Watched.cs") return;
                        File.WriteAllText(@"{{Started}}", "");
                        while (File.Exists(@"{{Hold}}"))
                        {
                            tree.CancellationToken.ThrowIfCancellationRequested();
                            Thread.Sleep(10);
                        }
                        tree.ReportDiagnostic(Diagnostic.Create(Rule, tree.Tree.GetRoot().GetLocation()));
                    });
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var emitted = CSharpCompilation.Create("Gate", [CSharpSyntaxTree.ParseText(source)], references, new(OutputKind.DynamicallyLinkedLibrary)).Emit(Path.Combine(_directory, "analyzer", "Gate.dll"));
        Assert.True(emitted.Success, string.Join("; ", emitted.Diagnostics));
    }

    /// <summary>A client with both files open and the analysis of the watched one under way.</summary>
    private async Task<(WorkspaceClient Client, Task<DocumentUpdateResult> Analysis)> AnalyzingAsync()
    {
        var client = new WorkspaceClient();
        await client.LoadAsync(new(Path.Combine(_directory, "Project.csproj")));
        await client.UpdateDocumentAsync(new(OtherPath, Other, 1, Analyze: false));
        await File.WriteAllTextAsync(Hold, "");
        var analysis = client.UpdateDocumentAsync(new(WatchedPath, Watched, 1));
        var waited = Stopwatch.StartNew();
        while (!File.Exists(Started))
        {
            Assert.False(analysis.IsCompleted, "The analysis ended without the project's analyzer.");
            Assert.True(waited.Elapsed < TimeSpan.FromMinutes(1), "The analyzer was not started.");
            await Task.Delay(20);
        }
        return (client, analysis);
    }

    private static string[] Ids(DocumentUpdateResult result) => [.. result.Diagnostics.Where(diagnostic => diagnostic.Severity != "Hidden").Select(diagnostic => diagnostic.Id)];

    [Fact]
    public async Task ABodyEditedElsewhereNeitherWaitsForAnAnalysisNorDiscardsIt()
    {
        var (client, analysis) = await AnalyzingAsync();
        await using var _ = client;
        var edited = await client.UpdateDocumentAsync(new(OtherPath, Other.Replace("return 1", "return 2", StringComparison.Ordinal), 2, Analyze: false)).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal((true, false), (edited.Accepted, edited.DeclarationsChanged));
        File.Delete(Started);
        File.Delete(Hold);
        // Nobody analyzes this file again because of a method body in another one, so the result has to stand.
        var result = await analysis.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.True(result.Accepted);
        Assert.Equal(["GATE1"], Ids(result));
        Assert.False(File.Exists(Started), "The file was analyzed again.");
    }

    [Fact]
    public async Task ADeclarationChangedElsewhereIsSeenByTheAnalysisItOvertook()
    {
        var (client, analysis) = await AnalyzingAsync();
        await using var _ = client;
        var edited = await client.UpdateDocumentAsync(new(OtherPath, Other.Replace("Value", "Amount", StringComparison.Ordinal), 2, Analyze: false)).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal((true, true), (edited.Accepted, edited.DeclarationsChanged));
        File.Delete(Hold);
        var result = await analysis.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.True(result.Accepted);
        Assert.Equal(["CS1061", "GATE1"], Ids(result));
    }

    [Fact]
    public async Task AFileClosedDuringItsAnalysisStaysClosed()
    {
        var (client, analysis) = await AnalyzingAsync();
        await using var _ = client;
        await client.CloseDocumentAsync(WatchedPath).WaitAsync(TimeSpan.FromSeconds(30));
        File.Delete(Hold);
        Assert.False((await analysis.WaitAsync(TimeSpan.FromMinutes(1))).Accepted);
        Assert.False((await client.AnalyzeDocumentAsync(new(WatchedPath, 1))).Accepted);
    }
}
