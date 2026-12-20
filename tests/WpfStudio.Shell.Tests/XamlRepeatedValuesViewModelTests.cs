using WpfStudio.App.Features.WpfExplorer;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>The Repeated values section of WPF Explorer's Cleanup tab against a fake host: listing, targets, the key, staleness and the reviewed edit.</summary>
public sealed class XamlRepeatedValuesViewModelTests
{
    private const string Folder = @"C:\Shop";
    private const string Window = @"C:\Shop\App\MainWindow.xaml";
    private const string Colors = @"C:\Shop\App\Themes\Colors.xaml";

    private static XamlRepeatedValueOccurrence Place(int line) => new(Window, "App", line, 13, line * 40, 7, "Background", "Border", "#2D2D30", "HASH");

    /// <summary>Three places; the existing resource reaches the first two, App.xaml all three, and the file's own resources hold "Taken".</summary>
    private static XamlRepeatedValueGroup Group() => new("Color|#FF2D2D30", XamlRepeatedValueKinds.Color, "#FF2D2D30", "#2D2D30", [Place(3), Place(4), Place(9)],
        "Background2D2D30Brush",
        [
            new("existing:PanelBackground", "Use 'PanelBackground' (Colors.xaml)", Colors, [], [new(2, "'PanelBackground' is declared in Colors.xaml, which a StaticResource here cannot reach.")], "PanelBackground"),
            new(@"app:C:\Shop\App\App.xaml", "App.xaml (App, the whole application)", @"C:\Shop\App\App.xaml", ["Accent"], []),
            new("own", "This file's resources (MainWindow.xaml)", Window, ["Taken"], []),
        ], "PanelBackground", Colors, 4);

    private sealed class Host : IXamlRepeatedValuesHost
    {
        public WorkspaceSnapshot? Workspace { get; set; } = new(Folder + @"\Shop.sln", "10.0", [new("1", "App", Folder + @"\App\App.csproj", "net10.0", null, true, [])], []);
        public CancellationToken Lifetime => CancellationToken.None;
        public long SourceRevision { get; set; } = 1;
        public event Action? SourcesChanged;
        public void RaiseSourcesChanged() => SourcesChanged?.Invoke();
        public Task GuardAsync(Func<Task> action) => action();
        public string Status = "";
        public void ReportStatus(string status) => Status = status;
        public IReadOnlyList<XamlDocumentOverlay> Overlays = [new(Window, "<Window/>", 7)];
        public IReadOnlyList<XamlDocumentOverlay> OpenXamlOverlays() => Overlays;
        public XamlRepeatedValuesResult Result = new(1, true, [Group()], 12, 1, 800, Limits: ["1 XAML file is not well-formed XML, so its values are not looked at"]);
        public List<XamlRepeatedValuesRequest> Requests = [];

        public Task<XamlRepeatedValuesResult> FindXamlRepeatedValuesAsync(XamlRepeatedValuesRequest request, CancellationToken token)
        {
            Requests.Add(request);
            return Task.FromResult(Result with { Generation = request.Generation });
        }

        public XamlRepeatedValueEditRequest? Edit;
        public XamlRefactoringResult EditResult = new(new WorkspaceEditResult([new(Window, 7, [new TextEdit(120, 7, "{StaticResource PanelBackground}")], "HASH")], []));

        public Task<XamlRefactoringResult> EditXamlRepeatedValuesAsync(XamlRepeatedValueEditRequest request, CancellationToken token)
        {
            Edit = request;
            return Task.FromResult(EditResult);
        }

        public (string Path, int Line)? Navigated;

        public Task NavigateAsync(string path, int line, int column)
        {
            Navigated = (path, line);
            return Task.CompletedTask;
        }

        public string? ReviewTitle;
        public bool Accept = true;

        public Task<bool> ReviewAsync(string title, WorkspaceEditResult edit)
        {
            ReviewTitle = title;
            return Task.FromResult(Accept);
        }
    }

    private static async Task<(XamlRepeatedValuesViewModel Repeated, Host Host)> SearchedAsync(string? scope = null)
    {
        var host = new Host();
        var repeated = new XamlRepeatedValuesViewModel(() => scope);
        repeated.Attach(host);
        repeated.SetWorkspace(host.Workspace);
        await repeated.FindCommand.ExecuteAsync(null);
        return (repeated, host);
    }

    [Fact]
    public async Task ListsGroupsWithWhatWasReadAndOpensThePlaces()
    {
        var (repeated, host) = await SearchedAsync(Folder + @"\App\App.csproj");
        var request = Assert.Single(host.Requests);
        Assert.Equal((Folder + @"\App\App.csproj", 4), (request.ProjectPath, request.MinimumOccurrences));
        Assert.Same(host.Overlays, request.Overlays);
        var group = Assert.Single(repeated.Groups);
        Assert.Equal(("Color", "#2D2D30", 3), (group.KindTitle, group.Display, group.Count));
        Assert.Equal("= {StaticResource PanelBackground} (Colors.xaml:4)", group.Resource);
        Assert.Contains("12 XAML files", repeated.Summary);
        Assert.Contains("1 matching an existing resource", repeated.Summary);
        Assert.Contains("not well-formed", repeated.Limits);
        Assert.True(repeated.HasResults);
        Assert.True(repeated.IsExpanded);
        Assert.False(repeated.IsStale);

        Assert.Equal("App/MainWindow.xaml:4", group.Occurrences[1].Location);
        await repeated.OpenCommand.ExecuteAsync(group.Occurrences[1]);
        Assert.Equal((Window, 4), host.Navigated);

        host.SourceRevision++;
        host.RaiseSourcesChanged();
        Assert.True(repeated.IsStale);

        repeated.Minimum = 8;
        await repeated.FindCommand.ExecuteAsync(null);
        Assert.Equal(8, host.Requests[^1].MinimumOccurrences);
        Assert.False(repeated.IsStale);
    }

    [Fact]
    public async Task TheTargetDecidesWhichPlacesAreTickedAndWhetherAKeyIsNeeded()
    {
        var (repeated, _) = await SearchedAsync();
        var group = repeated.Groups[0];
        // The existing resource comes first and cannot serve the third place.
        Assert.Equal("PanelBackground", group.Target!.ExistingKey);
        Assert.False(group.IsNewResource);
        Assert.Null(group.KeyProblem);
        Assert.Equal([true, true, false], group.Occurrences.Select(item => item.IsChecked));
        Assert.Contains("cannot reach", group.Occurrences[2].Reason);
        Assert.False(group.Occurrences[2].CanCheck);
        Assert.Equal("2 of 3 places", group.Chosen);

        group.Target = group.Targets[2];
        Assert.True(group.IsNewResource);
        Assert.Equal("Background2D2D30Brush", group.Key);
        Assert.Equal([true, true, true], group.Occurrences.Select(item => item.IsChecked));
        Assert.Null(group.Occurrences[2].Reason);
        Assert.Null(group.KeyProblem);
        group.Key = "Taken";
        Assert.Contains("already has", group.KeyProblem);
        group.Key = "9 lives";
        Assert.Contains("starts with a letter", group.KeyProblem);
        group.Key = "PanelInk";
        Assert.Null(group.KeyProblem);
        group.Occurrences[0].IsChecked = false;
        Assert.Equal([1, 2], group.ChosenIndexes());
    }

    [Fact]
    public void AKeyANearerDictionaryHoldsUnticksThosePlacesAndSaysSo()
    {
        XamlRepeatedValueTarget app = new(@"app:C:\Shop\App\App.xaml", "App.xaml (App, the whole application)", @"C:\Shop\App\App.xaml", [], [],
            Shadows: [new("the StackPanel resources in MainWindow.xaml", ["Gap"], [0, 1]), new("MainWindow.xaml's resources", ["Edge"], [0, 1, 2])]);
        var group = new XamlRepeatedValueGroupItem(Group() with { Targets = [app] }, Folder);
        Assert.Equal([true, true, true], group.Occurrences.Select(item => item.IsChecked));

        group.Key = "Gap";
        Assert.Null(group.KeyProblem);
        Assert.Contains("2 places, which stay as written", group.KeyNote);
        Assert.Equal([false, false, true], group.Occurrences.Select(item => item.IsChecked));
        Assert.Contains("the StackPanel resources in MainWindow.xaml", group.Occurrences[0].Reason);
        Assert.Equal("1 of 3 places", group.Chosen);

        group.Key = "Edge";
        Assert.Contains("every place", group.KeyProblem);
        Assert.Null(group.KeyNote);

        group.Key = "Fresh";
        Assert.Null(group.KeyProblem);
        Assert.Null(group.KeyNote);
        Assert.Equal([true, true, true], group.Occurrences.Select(item => item.IsChecked));
    }

    [Fact]
    public async Task ReviewSendsTheChoicesAndMarksTheResultOutOfDate()
    {
        var (repeated, host) = await SearchedAsync();
        var group = repeated.Groups[0];
        repeated.SelectedGroup = group;
        group.Target = group.Targets[1];
        group.Key = "PanelInk";
        group.IsDynamic = true;
        Assert.True(repeated.CanReview);
        await repeated.ReviewCommand.ExecuteAsync(null);
        var edit = host.Edit!;
        Assert.Equal((@"app:C:\Shop\App\App.xaml", "PanelInk", true), (edit.TargetId, edit.Key, edit.Dynamic));
        Assert.Equal([0, 1, 2], edit.Occurrences);
        Assert.Same(host.Overlays, edit.Overlays);
        Assert.Equal("Use resource 'PanelInk' in 3 places", host.ReviewTitle);
        Assert.True(repeated.IsStale);

        // Once out of date, nothing more is changed until the next search.
        host.Edit = null;
        await repeated.ReviewCommand.ExecuteAsync(null);
        Assert.Null(host.Edit);
        Assert.Contains("Search again", host.Status);
    }

    [Fact]
    public async Task AWorkerRefusalOrADeclinedReviewChangesNothing()
    {
        var (repeated, host) = await SearchedAsync();
        repeated.SelectedGroup = repeated.Groups[0];
        host.EditResult = new(null, "MainWindow.xaml changed since the search. Search again.");
        await repeated.ReviewCommand.ExecuteAsync(null);
        Assert.Null(host.ReviewTitle);
        Assert.Contains("changed since the search", host.Status);
        Assert.False(repeated.IsStale);

        host.EditResult = new(new WorkspaceEditResult([new(Window, 7, [new TextEdit(120, 7, "{StaticResource PanelBackground}")], "HASH")], []));
        host.Accept = false;
        await repeated.ReviewCommand.ExecuteAsync(null);
        Assert.Equal("Use resource 'PanelBackground' in 2 places", host.ReviewTitle);
        Assert.False(repeated.IsStale);
    }

    [Fact]
    public async Task UseEverywhereSearchesAgainAndReviewsEveryPlaceTheResourceServes()
    {
        var (repeated, host) = await SearchedAsync();
        repeated.Groups[0].Target = repeated.Groups[0].Targets[2];
        await repeated.UseResourceEverywhereAsync(XamlRepeatedValueKinds.Color, "#FF2D2D30", "PanelBackground");
        Assert.Equal(2, host.Requests.Count);
        Assert.Equal(("existing:PanelBackground", "PanelBackground"), (host.Edit!.TargetId, host.Edit.Key));
        Assert.Equal([0, 1], host.Edit.Occurrences);
        Assert.Same(repeated.Groups[0], repeated.SelectedGroup);

        host.Edit = null;
        await repeated.UseResourceEverywhereAsync(XamlRepeatedValueKinds.Color, "#FF2D2D30", "Other");
        Assert.Null(host.Edit);
        Assert.Contains("'Other'", host.Status);
    }

    [Fact]
    public async Task AnotherWorkspaceForgetsTheGroups()
    {
        var (repeated, _) = await SearchedAsync();
        repeated.SetWorkspace(new(@"C:\Other\Other.sln", "10.0", [], []));
        Assert.Empty(repeated.Groups);
        Assert.False(repeated.HasResults);
        Assert.Null(repeated.SelectedGroup);
    }
}
