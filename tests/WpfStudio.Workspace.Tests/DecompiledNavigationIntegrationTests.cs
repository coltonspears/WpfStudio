using System.Diagnostics;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Go to definition into the framework through the real worker: a restored project's call to Enumerable.Where opens the decompiled
/// implementation of System.Linq, not its reference assembly, and continues from there into the core library. Only this class sets
/// WPFSTUDIO_DECOMPILED_SOURCES, which the worker it starts inherits, so the person running the tests keeps their own cache.
/// </summary>
public sealed class DecompiledNavigationIntegrationTests : IAsyncLifetime
{
    private const string UseText = "using System.Linq;\nnamespace App;\npublic static class Use\n{\n    public static int Positive(int[] items) => items.Where(item => item > 0).Count();\n}\n";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-DecompiledNavigation-" + Guid.NewGuid().ToString("N"));
    private string? _previousCache;
    private string Project => Path.Combine(_root, "App", "App.csproj");
    private string Use => Path.Combine(_root, "App", "Use.cs");
    private string Cache => Path.Combine(_root, "decompiled");

    public async Task InitializeAsync()
    {
        _previousCache = Environment.GetEnvironmentVariable("WPFSTUDIO_DECOMPILED_SOURCES");
        Environment.SetEnvironmentVariable("WPFSTUDIO_DECOMPILED_SOURCES", Cache);
        Directory.CreateDirectory(Path.GetDirectoryName(Project)!);
        await File.WriteAllTextAsync(Project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Use, UseText);
        using var restore = Process.Start(new ProcessStartInfo("dotnet", "restore App.csproj --nologo -v q") { WorkingDirectory = Path.GetDirectoryName(Project)!, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await restore.WaitForExitAsync();
        Assert.Equal(0, restore.ExitCode);
    }

    public Task DisposeAsync()
    {
        Environment.SetEnvironmentVariable("WPFSTUDIO_DECOMPILED_SOURCES", _previousCache);
        if (Directory.Exists(_root))
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            try { Directory.Delete(_root, true); } catch (IOException) { }
        }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task TheTypeOfAVariableIsFoundInTheSolutionOrDecompiled()
    {
        const string code = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            class Order { }
            class Shop
            {
                Order? last;
                List<Order> Orders => [];
                Task<Order[]> LoadAsync() => null!;
                void Clear() { }
                void Run(Dictionary<string, Order> byName, IEnumerable<int> numbers)
                {
                    var first = Orders[0];
                    var loading = LoadAsync();
                    foreach (var pair in byName) { }
                    Clear();
                }
            }
            """;
        await using var engine = new WorkspaceClient();
        await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        Assert.True((await engine.UpdateDocumentAsync(new(Use, code, 1, Analyze: false))).Accepted);
        Task<DecompiledSourceResult> TypeAt(string text) =>
            engine.GetDecompiledSourceAsync(new(Use, code.IndexOf(text, StringComparison.Ordinal) + 1, 1, Decompile: false) { OfType = true });

        // Of a list, an array or a task it is what is inside, as long as that is written here.
        foreach (var name in new[] { "last;", "Orders =>", "LoadAsync() =>", "byName,", "first =", "loading =", "pair in" })
        {
            var result = await TypeAt(name);
            Assert.True(result.Locations is [{ Line: 3 }], $"{name}: {result.Status} {string.Join(", ", result.Locations)}");
        }

        var numbers = await TypeAt("numbers)");
        Assert.True(numbers.Pending, numbers.Status);
        Assert.Equal("System.Collections.Generic.IEnumerable", numbers.TypeName);
        var nothing = await TypeAt("Clear() {");
        Assert.Empty(nothing.Locations);
        Assert.Equal("This method returns nothing, so there is no type to go to.", nothing.Status);
    }

    [Fact]
    public async Task EnumerableWhereOpensTheDecompiledImplementationAndContinuesFromIt()
    {
        await using var engine = new WorkspaceClient();
        var snapshot = await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        Assert.True((await engine.UpdateDocumentAsync(new(Use, UseText, 1, Analyze: false))).Accepted, string.Join(" | ", snapshot.Issues.Select(issue => issue.Message)));
        int where = UseText.IndexOf("Where", StringComparison.Ordinal) + 2;

        // Go to definition itself has nowhere to go: the method is declared in an assembly.
        var definition = await engine.FindDefinitionAsync(new DocumentPositionRequest(Use, where, 1));
        Assert.Empty(definition.Locations);

        // Asked without decompiling, the worker says what it would decompile.
        var pending = await engine.GetDecompiledSourceAsync(new(Use, where, 1, Decompile: false));
        Assert.True(pending.Pending, pending.Status);
        Assert.Equal("System.Linq.Enumerable", pending.TypeName);

        var result = await engine.GetDecompiledSourceAsync(new(Use, where, 1));
        var location = Assert.Single(result.Locations);
        Assert.Null(result.Status);
        Assert.StartsWith(Path.GetFullPath(Cache), location.Path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("Enumerable [decompiled].cs", location.Path, StringComparison.Ordinal);
        var text = await File.ReadAllTextAsync(location.Path);
        Assert.StartsWith("Where", text[location.Start..], StringComparison.Ordinal);
        Assert.Equal(text[..location.Start].Count(c => c == '\n') + 1, location.Line);
        // The implementation was found: the header names the shared runtime's System.Linq, and the code has bodies.
        var header = string.Join('\n', text.Split('\n').TakeWhile(line => line.StartsWith("//", StringComparison.Ordinal)));
        Assert.Contains("System.Linq, Version=", header, StringComparison.Ordinal);
        Assert.DoesNotContain("not available", header, StringComparison.Ordinal);
        Assert.Contains(Path.DirectorySeparatorChar + "shared" + Path.DirectorySeparatorChar, header, StringComparison.Ordinal);
        // A reference assembly decompiles to bodies of "throw null".
        Assert.DoesNotContain("throw null", text, StringComparison.Ordinal);

        // Its IL is read from the same assembly.
        var disassembled = await engine.GetIntermediateLanguageAsync(new(location.Path, location.Start + 2, 1));
        Assert.True(disassembled.Path is not null, disassembled.Status);
        var instructions = await File.ReadAllTextAsync(disassembled.Path);
        Assert.StartsWith("// System.Linq.Enumerable.Where", instructions, StringComparison.Ordinal);
        Assert.Contains("cil managed", instructions, StringComparison.Ordinal);

        // Again: the cached file, with no need to decompile.
        var again = await engine.GetDecompiledSourceAsync(new(Use, where, 1, Decompile: false));
        Assert.False(again.Pending);
        Assert.Equal(location, Assert.Single(again.Locations));

        // From the decompiled file onward: a parameter's type leads to IEnumerable<T>, decompiled from the core library.
        int parameter = text.IndexOf("IEnumerable<TSource> source", location.Start, StringComparison.Ordinal) + 2;
        Assert.True(parameter > 1);
        var onward = await engine.GetDecompiledSourceAsync(new(location.Path, parameter, 0));
        var next = Assert.Single(onward.Locations);
        Assert.NotEqual(location.Path, next.Path);
        Assert.EndsWith("IEnumerable [decompiled].cs", next.Path, StringComparison.Ordinal);
        var nextText = await File.ReadAllTextAsync(next.Path);
        Assert.StartsWith("IEnumerable", nextText[next.Start..], StringComparison.Ordinal);
    }
}
