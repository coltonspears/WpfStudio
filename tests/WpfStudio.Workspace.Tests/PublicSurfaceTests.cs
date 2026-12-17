using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>Which edits change declarations that another project can use, so that a project left unloaded is not broken unseen.</summary>
public sealed class PublicSurfaceTests
{
    private const string Library = """
        namespace Shop;
        public class Catalog
        {
            public int Count(int limit) { var found = limit; return Helper(found); }
            private int Helper(int value) => value;
            internal void Reset() { }
            protected string? Name { get; set; }
        }
        public record Item(string Title);
        """;

    private static async Task<string[]> ChangedAsync(string before, string after)
    {
        using var fixture = RoslynFixture.Create(before);
        var changed = fixture.Solution.WithDocumentText(fixture.Document.Id, SourceText.From(after));
        var changes = await PublicSurface.ChangedAsync(fixture.Solution, changed, CancellationToken.None);
        return changes.SelectMany(change => change.Symbols).ToArray();
    }

    [Fact]
    public async Task ARenamedOrChangedPublicDeclarationIsReported()
    {
        Assert.Equal(["Catalog.Count(int)"], await ChangedAsync(Library, Library.Replace("Count(int limit)", "Total(int limit)")));
        // Another project can pass the argument by its name.
        Assert.Equal(["Catalog.Count(int)"], await ChangedAsync(Library, Library.Replace("Count(int limit) { var found = limit;", "Count(int max) { var found = max;")));
        Assert.NotEmpty(await ChangedAsync(Library, Library.Replace("protected string? Name { get; set; }", "protected string? Name { get; private set; }")));
        // A record's parameter is a public property and a constructor parameter.
        var record = await ChangedAsync(Library, Library.Replace("Item(string Title)", "Item(string Heading)"));
        Assert.Contains("Item.Item(string)", record);
        Assert.Contains("Item.Title", record);
        Assert.Contains("Catalog", await ChangedAsync(Library, Library.Replace("public class Catalog", "public class Inventory")));
        Assert.Contains("Catalog", await ChangedAsync(Library, Library.Replace("namespace Shop;", "namespace Store;")));
    }

    [Fact]
    public async Task PrivateLocalAndAddedDeclarationsAreNot()
    {
        Assert.Empty(await ChangedAsync(Library, Library.Replace("Helper(", "Compute(")));
        Assert.Empty(await ChangedAsync(Library, Library.Replace("found", "result")));
        Assert.Empty(await ChangedAsync(Library, Library.Replace("internal void Reset()", "internal void Clear()")));
        Assert.Empty(await ChangedAsync(Library, Library.Replace("private int Helper", "public int Extra() => 1;\n    private int Helper")));
        Assert.Empty(await ChangedAsync(Library, Library.Replace("return Helper(found);", "return Helper(found) + 1;")));
    }

    [Fact]
    public async Task AnInternalDeclarationCountsWhenTheAssemblyShowsItsInternals()
    {
        var shown = "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Shop.Tests\")]\n" + Library;
        Assert.Equal(["Catalog.Reset()"], await ChangedAsync(shown, shown.Replace("internal void Reset()", "internal void Clear()")));
    }

    [Fact]
    public async Task ADeclarationMovedToAnotherFileIsNotGone()
    {
        using var fixture = RoslynFixture.Create(Library);
        var withoutItem = fixture.Solution.WithDocumentText(fixture.Document.Id, SourceText.From(Library.Replace("public record Item(string Title);", "")));
        var moved = withoutItem.AddDocument(DocumentId.CreateNewId(fixture.Document.Project.Id), "Item.cs", SourceText.From("namespace Shop;\npublic record Item(string Title);\n"));
        Assert.Empty(await PublicSurface.ChangedAsync(fixture.Solution, moved, CancellationToken.None));
        var removed = (await PublicSurface.ChangedAsync(fixture.Solution, withoutItem, CancellationToken.None)).Single().Symbols;
        Assert.Contains("Item", removed);
        Assert.Contains("Item.Title", removed);
    }
}
