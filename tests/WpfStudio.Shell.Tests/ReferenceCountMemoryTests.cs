using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core;

namespace WpfStudio.Shell.Tests;

/// <summary>A file opened again shows the counts it had until the language services have counted it.</summary>
public sealed class ReferenceCountMemoryTests : IDisposable
{
    private const string Text = "class Order { }";
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-Counts-").FullName;
    private readonly WorkspaceStateStore<RememberedCounts> _store;
    private readonly string _solution;
    private readonly string _file;

    public ReferenceCountMemoryTests()
    {
        _store = new("reference-counts", Path.Combine(_root, "state"));
        _solution = Path.Combine(_root, "Shop.slnx");
        _file = Path.Combine(_root, "Order.cs");
    }

    [Fact]
    public async Task CountsComeBackForTheSameTextOnly()
    {
        using (var memory = new ReferenceCountMemory(_store))
        {
            Assert.False(await memory.OpenAsync(_solution));
            memory.Remember(_file, Text, Counts(7));
            await memory.SaveAsync();
        }

        using var next = new ReferenceCountMemory(_store);
        Assert.Null(next.For(_file, Text));
        Assert.True(await next.OpenAsync(_solution));

        Assert.Equal(7, Assert.Single(next.For(_file, Text)!).References);
        Assert.Null(next.For(_file, Text + " "));
        Assert.Null(next.For(Path.Combine(_root, "Other.cs"), Text));
    }

    [Fact]
    public async Task EachSolutionHasItsOwnAndSwitchingSavesTheLast()
    {
        var other = Path.Combine(_root, "Other.slnx");
        using var memory = new ReferenceCountMemory(_store);
        await memory.OpenAsync(_solution);
        memory.Remember(_file, Text, Counts(3));

        await memory.OpenAsync(other);
        Assert.Null(memory.For(_file, Text));
        memory.Remember(_file, Text, Counts(4));
        await memory.OpenAsync(null);
        Assert.Null(memory.For(_file, Text));

        await memory.OpenAsync(_solution);
        Assert.Equal(3, Assert.Single(memory.For(_file, Text)!).References);
        await memory.OpenAsync(other);
        Assert.Equal(4, Assert.Single(memory.For(_file, Text)!).References);
    }

    [Fact]
    public async Task OnlyTheFilesCountedLastAreKept()
    {
        using var memory = new ReferenceCountMemory(_store);
        await memory.OpenAsync(_solution);
        for (int index = 0; index <= ReferenceCountMemory.MaximumFiles; index++) memory.Remember(Path.Combine(_root, index + ".cs"), Text, Counts(index));
        memory.Remember(Path.Combine(_root, "1.cs"), Text, Counts(1));
        memory.Remember(Path.Combine(_root, "new.cs"), Text, Counts(1));

        Assert.Null(memory.For(Path.Combine(_root, "0.cs"), Text));
        Assert.NotNull(memory.For(Path.Combine(_root, "1.cs"), Text));
        Assert.Null(memory.For(Path.Combine(_root, "2.cs"), Text));
    }

    [Fact]
    public async Task AnEditorShowsWhatIsRememberedUntilTheTextChangesOrIsCounted()
    {
        await using var test = new ShellTestContext();
        var project = await test.CreateFileAsync(Path.Combine("Shop", "Shop.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var source = await test.CreateFileAsync(Path.Combine("Shop", "Order.cs"), Text);
        var memory = test.Services.GetRequiredService<ReferenceCountMemory>();
        await memory.OpenAsync(project);
        memory.Remember(source, Text, Counts(5));

        await test.Shell.OpenDocumentAsync(source);
        var editor = test.Shell.ActiveDocument!;

        Assert.Equal(5, Assert.Single(editor.CurrentCodeLenses!).References);
        // Nothing takes them for counted: the first real counts are still due.
        Assert.True(editor.CodeLensVersion < 0);

        editor.ShowCounts(new CodeLensResult(editor.State.Version, Counts(6), Complete: true));
        Assert.Equal(6, Assert.Single(editor.CurrentCodeLenses!).References);
        Assert.Equal(6, Assert.Single(memory.For(source, Text)!).References);

        editor.State.Content += " ";
        Assert.Null(editor.CurrentCodeLenses);
    }

    private static CodeLensEntry[] Counts(int references) => [new(1, 6, "Order", references, 0)];

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
