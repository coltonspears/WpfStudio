using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;
using Xunit.Abstractions;

namespace WpfStudio.Workspace.Tests;

public sealed class CodeActionFixAllTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Unhurried = TimeSpan.FromMinutes(2);

    private static readonly string[] ThreeFiles =
    [
        "using System.Te$$xt;\nusing System;\nclass A { void M() => Console.WriteLine(); }\n",
        "using System.Text;\nclass B { }\n",
        "using System.Text;\nclass C { StringBuilder s = new(); }\n",
    ];

    [Fact]
    public async Task UnusedUsingsCanBeRemovedFromTheDocumentTheProjectOrTheSolution()
    {
        using var fixture = RoslynFixture.Create(ThreeFiles);
        var candidates = await CodeActionCatalog.GetAsync(fixture.Document, new TextSpan(fixture.Position, 0), CancellationToken.None, Unhurried);
        output.WriteLine(string.Join(Environment.NewLine, candidates.Select(c => c.Kind + ": " + c.Title)));
        var fix = candidates.First(c => c.Kind == "Fix" && c.Title.Contains("using", StringComparison.OrdinalIgnoreCase) && CodeActionFixAll.ScopeOf(c.Action) is null);
        var titles = candidates.Select(c => c.Title).ToList();
        var index = titles.IndexOf(fix.Title);
        // The three entries follow the fix they repeat, in scope order.
        Assert.Equal([fix.Title + " › Fix all in document", fix.Title + " › Fix all in project", fix.Title + " › Fix all in solution"], titles.Skip(index + 1).Take(3));

        var document = await ChangesAsync(fixture, candidates, fix.Title + " › Fix all in document");
        var single = Assert.Single(document);
        Assert.DoesNotContain("System.Text", single.After.ToString());
        Assert.Contains("using System;", single.After.ToString());

        var project = await ChangesAsync(fixture, candidates, fix.Title + " › Fix all in project");
        // The third file uses StringBuilder, so its using stays.
        Assert.Equal(2, project.Count);
        Assert.All(project, change => Assert.DoesNotContain("System.Text", change.After.ToString()));
        Assert.Equal(2, (await ChangesAsync(fixture, candidates, fix.Title + " › Fix all in solution")).Count);
    }

    [Fact]
    public async Task AFixAllThatRunsOutOfTimeSaysSo()
    {
        using var fixture = RoslynFixture.Create(ThreeFiles);
        var candidates = await CodeActionCatalog.GetAsync(fixture.Document, new TextSpan(fixture.Position, 0), CancellationToken.None, Unhurried);
        var entry = candidates.First(c => CodeActionFixAll.ScopeOf(c.Action) == FixAllScope.Solution);
        var budget = CodeActionFixAll.Budget;
        CodeActionFixAll.Budget = TimeSpan.Zero;
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CodeActionCatalog.GetChangesAsync(entry.Action, fixture.Solution, CancellationToken.None));
            Assert.Contains("smaller scope", error.Message);
        }
        finally
        {
            CodeActionFixAll.Budget = budget;
        }
    }

    [Fact]
    public async Task RefactoringsOfferNoFixAll()
    {
        using var fixture = RoslynFixture.Create("class C { void M(bool ready) { i$$f (ready) { A(); } else { B(); } } void A() { } void B() { } }");
        var candidates = await CodeActionCatalog.GetAsync(fixture.Document, new TextSpan(fixture.Position, 0), CancellationToken.None, Unhurried);
        Assert.Contains(candidates, c => c.Title == "Invert if");
        Assert.DoesNotContain(candidates, c => CodeActionFixAll.ScopeOf(c.Action) is not null);
    }

    private async Task<IReadOnlyList<CodeActionFileChange>> ChangesAsync(RoslynFixture fixture, IReadOnlyList<CodeActionCandidate> candidates, string title)
    {
        var chosen = Assert.Single(candidates, c => c.Title == title);
        var changes = await CodeActionCatalog.GetChangesAsync(chosen.Action, fixture.Solution, CancellationToken.None);
        Assert.NotNull(changes);
        foreach (var change in changes) output.WriteLine(change.Path + ":\n" + change.After);
        return changes;
    }
}
