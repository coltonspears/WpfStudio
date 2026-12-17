using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Workspace.WpfRefactorings;
using Xunit.Abstractions;
using static WpfStudio.Workspace.Tests.WpfRefactoringHarness;

namespace WpfStudio.Workspace.Tests;

/// <summary>The WPF refactorings as Ctrl+. sees them: through <see cref="CodeActionCatalog"/>, and at what cost.</summary>
public sealed class WpfRefactoringCatalogTests(ITestOutputHelper output)
{
    // Which actions there are is tested here, not how many a loaded machine finds within the time an editor waits.
    private static readonly TimeSpan Unhurried = TimeSpan.FromMinutes(2);

    private static readonly string[] OurPhrases = ["dependency property", "notifying property", "[ObservableProperty]", "Implement INotifyPropertyChanged", "for attached property", "Add property '"];

    private async Task<IReadOnlyList<CodeActionCandidate>> CandidatesAsync(RoslynFixture fixture)
    {
        var candidates = await CodeActionCatalog.GetAsync(fixture.Document, new TextSpan(fixture.Position, 0), CancellationToken.None, Unhurried);
        output.WriteLine(string.Join(Environment.NewLine, candidates.Select(c => c.Kind + ": " + c.Title)));
        return candidates;
    }

    [Fact]
    public void ProvidersAreRegisteredWithTheCatalog() => Assert.True(CodeActionCatalog.RefactoringProviderCount >= WpfRefactoringCatalog.Create().Count());

    [Fact]
    public async Task DependencyPropertyActionsArriveEndToEnd()
    {
        using var fixture = RoslynFixture.Create("using System.Windows;\npublic class Gauge : FrameworkElement\n{\n    public double Va$$lue { get; set; }\n}\n", Wpf);
        var candidates = await CandidatesAsync(fixture);
        var convert = Assert.Single(candidates, c => c.Title == "Convert 'Value' to a dependency property");
        Assert.Equal("Refactor", convert.Kind);
        Assert.Contains(candidates, c => c.Title == "Convert 'Value' to a dependency property with a change callback");
        var changes = await CodeActionCatalog.GetChangesAsync(convert.Action, fixture.Solution, CancellationToken.None);
        Assert.Contains("public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(", Assert.Single(changes!).After.ToString());
    }

    [Fact]
    public async Task NotifyActionsArriveEndToEndOnTheClassName()
    {
        using var fixture = RoslynFixture.Create("public class Per$$son\n{\n    public int Age { get; set; }\n}\n");
        var candidates = await CandidatesAsync(fixture);
        Assert.Contains(candidates, c => c.Title == "Implement INotifyPropertyChanged in 'Person'");
    }

    [Fact]
    public async Task NothingOfOursInAClassThatHasNothingToDoWithWpf()
    {
        using var fixture = RoslynFixture.Create("public class Invoice\n{\n    public decimal To$$tal { get; set; }\n    public string Number { get; set; } = \"\";\n}\n", Wpf);
        var candidates = await CandidatesAsync(fixture);
        Assert.NotEmpty(candidates);
        Assert.DoesNotContain(candidates, c => OurPhrases.Any(phrase => c.Title.Contains(phrase, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task CaretInAMethodBodyAsksForNoSemanticModelThroughTheCatalog()
    {
        using var fixture = RoslynFixture.Create("using System.Windows;\npublic class Gauge : FrameworkElement\n{\n    public double Value { get; set; }\n    void M() { var x = 1$$; }\n}\n", Wpf);
        var requests = await CountRequestsAsync(fixture, () => CandidatesAsync(fixture));
        Assert.Equal(0, requests);
    }

    [Theory]
    [InlineData("void M() { var x = 1$$; }")]
    [InlineData("void M() { if (true) { Console$$.WriteLine(); } }")]
    [InlineData("int M() => 4$$2;")]
    [InlineData("public int Full { get { return 1$$; } set { } }")]
    [InlineData("private int _f$$ield;")]
    [InlineData("public Gauge() { Va$$lue = 2; }")]
    public async Task ProvidersDecideFromSyntaxWhenTheCaretIsElsewhere(string member)
    {
        using var fixture = RoslynFixture.Create($"using System;\nusing System.Windows;\npublic class Gauge : FrameworkElement\n{{\n    public double Value {{ get; set; }}\n    {member}\n}}\n", Wpf);
        var requests = await CountRequestsAsync(fixture, () => ActionsAsync(fixture));
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task CaretOnAPropertyDoesAskForTheModel()
    {
        // The counter above would pass trivially if it never counted: here it must.
        using var fixture = RoslynFixture.Create("using System.Windows;\npublic class Gauge : FrameworkElement\n{\n    public double Va$$lue { get; set; }\n}\n", Wpf);
        var requests = await CountRequestsAsync(fixture, () => ActionsAsync(fixture));
        Assert.True(requests > 0);
    }

    private static async Task<int> CountRequestsAsync<T>(RoslynFixture fixture, Func<Task<T>> work)
    {
        var count = 0;
        var id = fixture.Document.Id;
        void Count(DocumentId requested) { if (requested == id) Interlocked.Increment(ref count); }
        WpfRefactoringCatalog.SemanticModelRequested += Count;
        try { await work(); }
        finally { WpfRefactoringCatalog.SemanticModelRequested -= Count; }
        return count;
    }
}
