using System.Security.Cryptography;
using System.Text;
using WpfStudio.App.Features.WpfExplorer;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Shell.Tests;

/// <summary>The Cleanup tab of WPF Explorer against a fake host: listing, staleness, Ignore and the reviewed removal.</summary>
public sealed class XamlCleanupViewModelTests
{
    private const string Folder = @"C:\Shop";
    private const string Styles = @"C:\Shop\App\Styles.xaml";
    private const string Text = "<ResourceDictionary>\n    <SolidColorBrush x:Key=\"Spare\" Color=\"Red\"/>\n    <SolidColorBrush x:Key=\"Old\" Color=\"Red\"/>\n</ResourceDictionary>";
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static XamlCleanupFinding Unused(string key, string confidence = "Certain")
    {
        int start = Text.IndexOf($"    <SolidColorBrush x:Key=\"{key}\"", StringComparison.Ordinal);
        int end = Text.IndexOf('\n', start) + 1;
        return new(XamlCleanupKinds.UnusedResource, confidence, key, Styles, "App", 2, 5, start, 1, "Nothing uses it.", "Remove it.", Hash(Text), start, end - start);
    }

    private sealed class Host : IXamlCleanupHost
    {
        public WorkspaceSnapshot? Workspace { get; set; } = new(Folder + @"\Shop.sln", "10.0", [new("1", "App", Folder + @"\App\App.csproj", "net10.0", null, true, [])], []);
        public CancellationToken Lifetime => CancellationToken.None;
        public long SourceRevision { get; set; } = 1;
        public event Action? SourcesChanged;
        public void RaiseSourcesChanged() => SourcesChanged?.Invoke();
        public Task GuardAsync(Func<Task> action) => action();
        public string Status = "";
        public void ReportStatus(string status) => Status = status;
        public IReadOnlyList<XamlDocumentOverlay> OpenXamlOverlays() => [];
        public XamlCleanupResult Result = new(1, true, [Unused("Spare"), Unused("Old", "Likely")], 12, 1, 1500, Limits: ["1 XAML file could not be read"]);
        public XamlCleanupRequest? Request;
        /// <summary>When set, the analysis waits for it, as a slow worker would.</summary>
        public TaskCompletionSource<XamlCleanupResult>? Pending;

        public Task<XamlCleanupResult> AnalyzeXamlCleanupAsync(XamlCleanupRequest request, CancellationToken token)
        {
            Request = request;
            return Pending is { } pending ? pending.Task.WaitAsync(token) : Task.FromResult(Result with { Generation = request.Generation });
        }

        public (string Path, int Line)? Navigated;

        public Task NavigateAsync(string path, int line, int column)
        {
            Navigated = (path, line);
            return Task.CompletedTask;
        }

        public string Current = Text;

        public Task<string> ReadCurrentTextAsync(string path, CancellationToken token)
        {
            ReadOutsideRelease |= !_releasing;
            return Task.FromResult(Current);
        }

        /// <summary>Paths each Remove asked to release, and whether the reads and the review all ran inside that call.</summary>
        public List<IReadOnlyList<string>> Released = [];
        private bool _releasing;
        public bool ReadOutsideRelease;

        public async Task ReleasingOpenedFilesAsync(IReadOnlyList<string> paths, Func<Task> body)
        {
            Released.Add(paths);
            _releasing = true;
            try
            {
                await body();
            }
            finally
            {
                _releasing = false;
            }
        }

        public IReadOnlyList<FileChange>? Reviewed;
        public string? Warnings;
        public bool Accept = true;

        public Task<bool> ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string warnings)
        {
            ReadOutsideRelease |= !_releasing;
            Reviewed = changes;
            Warnings = warnings;
            return Task.FromResult(Accept);
        }

        public string? Copied;

        public bool CopyText(string text)
        {
            Copied = text;
            return true;
        }

        public Task<string?> PickExportPathAsync(string suggestedFileName) => Task.FromResult<string?>(null);
        public List<string> Ignored = [];
        public Task<IReadOnlyList<string>> LoadIgnoredAsync(string workspacePath, CancellationToken token) => Task.FromResult<IReadOnlyList<string>>([.. Ignored]);

        public Task SaveIgnoredAsync(string workspacePath, IReadOnlyList<string> keys, CancellationToken token)
        {
            Ignored = [.. keys];
            return Task.CompletedTask;
        }
    }

    private static async Task<(XamlCleanupViewModel Cleanup, Host Host)> AnalyzedAsync()
    {
        var host = new Host();
        var cleanup = new XamlCleanupViewModel();
        cleanup.Attach(host);
        cleanup.SetWorkspace(host.Workspace);
        await cleanup.AnalyzeCommand.ExecuteAsync(null);
        return (cleanup, host);
    }

    [Fact]
    public async Task ListsFindingsWithWhatWasReadAndWhatWasNot()
    {
        var (cleanup, host) = await AnalyzedAsync();
        Assert.Equal(["Whole solution", "App"], cleanup.Scopes.Select(scope => scope.Title));
        Assert.Null(host.Request!.ProjectPath);
        Assert.Equal(["Spare", "Old"], cleanup.Items.Select(item => item.Subject));
        Assert.All(cleanup.Items, item => Assert.Equal("App/Styles.xaml", item.RelativePath));
        Assert.Equal("Unused resources", cleanup.Items[0].KindTitle);
        Assert.Contains("12 XAML files, 1 project, 1.5 s", cleanup.Summary);
        Assert.Contains("1 XAML file could not be read", cleanup.Limits);
        Assert.True(cleanup.CanAct);
        Assert.False(cleanup.IsStale);

        await cleanup.OpenCommand.ExecuteAsync(cleanup.Items[1]);
        Assert.Equal((Styles, 2), host.Navigated);

        host.SourceRevision++;
        host.RaiseSourcesChanged();
        Assert.True(cleanup.IsStale);
    }

    [Fact]
    public async Task IgnoredFindingsAreHiddenAndRemembered()
    {
        var (cleanup, host) = await AnalyzedAsync();
        await cleanup.IgnoreCommand.ExecuteAsync(new List<object> { cleanup.Items[0] });
        Assert.Equal(["Old"], cleanup.Items.Select(item => item.Subject));
        Assert.Equal(["UnusedResource|App/Styles.xaml|Spare"], host.Ignored);
        cleanup.ShowIgnored = true;
        Assert.Equal(2, cleanup.Items.Count);
        Assert.True(cleanup.Items[0].IsIgnored);

        // A later analysis reads them back.
        var (again, _) = await AnalyzedAsync();
        var reopened = new XamlCleanupViewModel();
        reopened.Attach(host);
        await reopened.AnalyzeCommand.ExecuteAsync(null);
        Assert.Equal(["Old"], reopened.Items.Select(item => item.Subject));
        Assert.Equal(2, again.Items.Count);

        cleanup.CopyReportCommand.Execute(null);
        Assert.Contains("# XAML cleanup", host.Copied);
        Assert.DoesNotContain("`Spare`", host.Copied);
        Assert.Contains("`Old`", host.Copied);
    }

    [Fact]
    public async Task RemovesTheSelectionInOneReviewedEdit()
    {
        var (cleanup, host) = await AnalyzedAsync();
        await cleanup.RemoveCommand.ExecuteAsync(cleanup.Items.ToList());
        var change = Assert.Single(host.Reviewed!);
        Assert.Equal(Styles, change.Path);
        Assert.Equal(Text, change.Before);
        Assert.Equal("<ResourceDictionary>\n</ResourceDictionary>", change.After);
        Assert.Contains("Likely", host.Warnings);
        Assert.Contains(XamlCleanupReport.Blind, host.Warnings);
        Assert.Equal([Styles], Assert.Single(host.Released));
        Assert.False(host.ReadOutsideRelease);
        Assert.Empty(cleanup.Items);
        Assert.True(cleanup.IsStale);
    }

    [Fact]
    public async Task RefusesToRemoveFromAFileThatChanged()
    {
        var (cleanup, host) = await AnalyzedAsync();
        host.Current = Text + "\n";
        await cleanup.RemoveCommand.ExecuteAsync(cleanup.Items.ToList());
        Assert.Null(host.Reviewed);
        Assert.Contains("changed since the analysis", host.Status);
        // The file read for the check is released even though nothing was reviewed.
        Assert.Equal([Styles], Assert.Single(host.Released));
        Assert.False(host.ReadOutsideRelease);
        Assert.Equal(2, cleanup.Items.Count);

        host.Current = Text;
        host.SourceRevision++;
        await cleanup.RemoveCommand.ExecuteAsync(cleanup.Items.ToList());
        Assert.Null(host.Reviewed);
        Assert.True(cleanup.IsStale);
    }

    [Fact]
    public async Task ADeclinedReviewKeepsTheFindings()
    {
        var (cleanup, host) = await AnalyzedAsync();
        host.Accept = false;
        await cleanup.RemoveCommand.ExecuteAsync(new List<object> { cleanup.Items[0] });
        Assert.Equal("<ResourceDictionary>\n    <SolidColorBrush x:Key=\"Old\" Color=\"Red\"/>\n</ResourceDictionary>", Assert.Single(host.Reviewed!).After);
        Assert.Equal(2, cleanup.Items.Count);
        Assert.False(cleanup.IsStale);
        Assert.Single(host.Released);
        Assert.False(host.ReadOutsideRelease);
        // A Certain removal still says what the analysis cannot see.
        await cleanup.RemoveCommand.ExecuteAsync(new List<object> { cleanup.Items[0] });
        Assert.Contains(XamlCleanupReport.Blind, host.Warnings);
    }

    [Fact]
    public async Task ChangingWorkspaceStopsARunInsteadOfStayingBusy()
    {
        var host = new Host { Pending = new() };
        var cleanup = new XamlCleanupViewModel();
        cleanup.Attach(host);
        cleanup.SetWorkspace(host.Workspace);
        var run = cleanup.AnalyzeCommand.ExecuteAsync(null);
        Assert.True(cleanup.IsRunning);

        host.Workspace = host.Workspace! with { Path = @"C:\Other\Other.sln" };
        cleanup.SetWorkspace(host.Workspace);
        Assert.False(cleanup.IsRunning);
        await run;
        Assert.False(cleanup.AnalyzeCommand.IsRunning);
        Assert.False(cleanup.IsRunning);
        Assert.False(cleanup.HasResults);

        // The next run for the new workspace starts and finishes normally.
        host.Pending = null;
        await cleanup.AnalyzeCommand.ExecuteAsync(null);
        Assert.Equal(2, cleanup.Items.Count);
        Assert.False(cleanup.IsRunning);
    }
}
