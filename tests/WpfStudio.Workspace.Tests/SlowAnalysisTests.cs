using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// An open file whose analysis takes longer than the pause after which its project is checked, as in a large project or on a busy computer.
/// </summary>
public sealed class SlowAnalysisTests : IAsyncLifetime
{
    // Only a file that says so is slow, so that nothing else in the test waits.
    private const string SlowAnalyzer = """
        using System.Collections.Immutable;
        using System.Threading;
        using Microsoft.CodeAnalysis;
        using Microsoft.CodeAnalysis.Diagnostics;

        [DiagnosticAnalyzer(LanguageNames.CSharp)]
        public sealed class SlowAnalyzer : DiagnosticAnalyzer
        {
            private static readonly DiagnosticDescriptor Rule = new("SLOW1", "Slow", "Slow", "Test", DiagnosticSeverity.Warning, true);

            public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

            public override void Initialize(AnalysisContext context) => context.RegisterSyntaxTreeAction(tree =>
            {
                if (tree.Tree.ToString().Contains("// Slow"))
                {
                    Thread.Sleep(4000);
                }
            });
        }
        """;

    private const string Report = "namespace Shop;\npublic class Report\n{\n    private int _unused;\n}\n";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-SlowAnalysis-" + Guid.NewGuid().ToString("N"));

    private string Project => Path.Combine(_directory, "Shop.csproj");

    private string Source => Path.Combine(_directory, "Report.cs");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        CompileAnalyzer(Path.Combine(_directory, "SlowAnalyzer.dll"));
        await File.WriteAllTextAsync(Project, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup><Analyzer Include="SlowAnalyzer.dll" /></ItemGroup>
            </Project>
            """);
        await File.WriteAllTextAsync(Source, Report);

        var start = new ProcessStartInfo("dotnet", "restore --nologo -v q")
        {
            WorkingDirectory = _directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var restore = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start.");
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
            // The worker that loaded the analyzer may still be ending.
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task TheProjectIsNotCheckedWhileAnOpenFileIsStillBeingAnalyzed()
    {
        await using var client = new WorkspaceClient();
        await client.LoadAsync(new(Project));
        int pushed = 0;
        using var firstPush = new SemaphoreSlim(0);
        client.ProjectDiagnosticsChanged += (_, _) =>
        {
            Interlocked.Increment(ref pushed);
            firstPush.Release();
        };
        await client.UpdateDocumentAsync(new(Source, Report, 1));
        Assert.True(await firstPush.WaitAsync(TimeSpan.FromMinutes(2)));
        await client.UpdateDocumentAsync(new(Source, Report, 1));

        var analyzing = Stopwatch.StartNew();
        var slow = await client.UpdateDocumentAsync(new(Source, "// Slow\n" + Report, 2));

        // Otherwise the analyzer was not loaded and the test shows nothing.
        Assert.True(analyzing.Elapsed > TimeSpan.FromSeconds(3), $"The analysis took only {analyzing.Elapsed}.");
        Assert.Equal(5, Assert.Single(slow.Diagnostics, diagnostic => diagnostic.Id == "CS0169").Line);
        // A check that finished first would have compared its result with the previous text's, and had the editor start over.
        Assert.Equal(1, Volatile.Read(ref pushed));
    }

    private static void CompileAnalyzer(string path)
    {
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? throw new InvalidOperationException("The runtime names no assemblies.");
        var references = trusted.Split(Path.PathSeparator)
            .Select(file => MetadataReference.CreateFromFile(file));
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        var result = CSharpCompilation.Create("SlowAnalyzer", [CSharpSyntaxTree.ParseText(SlowAnalyzer)], references, options)
            .Emit(path);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }
}
