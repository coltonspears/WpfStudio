using System.Collections.Concurrent;
using WpfStudio.App.Features.Inspection;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Shell.Tests;

/// <summary>XAML Hot Reload in live inspection, against a fake session and a fake shell.</summary>
public sealed partial class InspectionViewModelTests
{
    private const string LaunchXaml = """
        <Window x:Class="Demo.MainWindow" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <StackPanel>
            <Button x:Name="Save" Margin="4"/>
          </StackPanel>
        </Window>
        """;

    private const string LaunchHash = "0123456789ABCDEF";
    private static readonly string XamlPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "WpfStudioHotReload", "MainWindow.xaml"));

    // Both instances point at the Button: column 5 is its '<' on line 3, as WPF reports an element's start.
    private static InspectionNode HotReloadNode(string id) => new(id, null, null, 1, "System.Windows.Controls.Button", "Save", null, true,
        Source: new("pack://application:,,,/Demo;component/MainWindow.xaml", 3, 5));

    private static InspectionElement MarginElement(InspectionNodeRequest request, int stamp = 0) => new(request.Revision, request.NodeId,
        [new("Margin", "System.Windows.FrameworkElement", "PresentationFramework", "System.Windows.Thickness", "4,4,4,4", "Local", false, false, false,
            PropertyId: "margin", EditToken: $"{request.NodeId}-{stamp}", CanEdit: true, EditableValue: "4,4,4,4")], null, true);

    private static (FakeSession Session, HotReloadHostStub Host, DocumentState Document, ConcurrentQueue<InspectionPropertyEdit> Edits) HotReloadSetup(
        Func<InspectionPropertyEdit, InspectionPropertyEditResult>? answer = null)
    {
        var edits = new ConcurrentQueue<InspectionPropertyEdit>();
        var session = new FakeSession { Nodes = [HotReloadNode("first"), HotReloadNode("second")], Inspect = request => Task.FromResult(MarginElement(request)) };
        session.Edit = request =>
        {
            edits.Enqueue(request);
            return Task.FromResult(answer?.Invoke(request) ?? new InspectionPropertyEditResult(request.OperationId, "Applied", MarginElement(new(request.Revision, request.NodeId), 1)));
        };
        var document = new DocumentState(XamlPath, LaunchXaml, diskHash: LaunchHash);
        var host = new HotReloadHostStub();
        host.Sources.Add(new XamlBuildSource(XamlPath, "SHA1", LaunchHash));
        host.Open.Add(document);
        return (session, host, document, edits);
    }

    [Fact]
    public async Task HotReloadSendsASavedValueToEveryRunningInstanceOfTheElement()
    {
        var (session, host, document, edits) = HotReloadSetup();
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);
        Assert.Equal(1, host.Watches);

        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"8,2\"", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadStatus.Contains("applied", StringComparison.Ordinal));

        var sent = edits.ToArray();
        Assert.Equal(["first", "second"], sent.Select(edit => edit.NodeId).Order().ToArray());
        Assert.All(sent, edit => Assert.Equal(("margin", "8,2", false, false), (edit.PropertyId, edit.Value, edit.IsNull, edit.Reset)));
        Assert.All(sent, edit => Assert.Equal(edit.NodeId + "-0", edit.EditToken));
        Assert.Equal("XAML Hot Reload: 1 change applied", model.HotReloadStatus);
        Assert.False(model.HotReloadNeedsRestart);
        Assert.Contains(host.Output, line => line.StartsWith("XAML Hot Reload · MainWindow.xaml: applied Margin = \"8,2\" on Button \"Save\"", StringComparison.Ordinal));
        Assert.False(model.IsPropertyOperationRunning);

        // Undone: the property is restored as the app started with it.
        document.Content = LaunchXaml;
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => edits.Count == 4);
        Assert.All(edits.Skip(2), edit => Assert.True(edit.Reset));
    }

    [Fact]
    public async Task HotReloadAppliesAPausedEditAfterTheDelay()
    {
        var (session, host, document, edits) = HotReloadSetup();
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false, HotReloadDelay = TimeSpan.FromMilliseconds(20) };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);

        // A keystroke that leaves the text unparsed, then the finished value: only the finished value is sent.
        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Edited);
        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"12\"", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Edited);
        await WaitForHotReloadAsync(() => edits.Count == 2);
        Assert.All(edits, edit => Assert.Equal("12", edit.Value));
    }

    [Fact]
    public async Task HotReloadListsStructuralChangesAsNeedingARestartAndRestartsTheApp()
    {
        var (session, host, document, edits) = HotReloadSetup();
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);

        document.Content = LaunchXaml.Replace("<Button x:Name=\"Save\" Margin=\"4\"/>", "<Button x:Name=\"Save\" Margin=\"4\"/><CheckBox/>", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadNeedsRestart);

        Assert.Empty(edits);
        Assert.Equal("XAML Hot Reload: 1 change needs a restart: <CheckBox> was added", model.HotReloadStatus);
        Assert.Contains(host.Output, line => line.Contains("needs a restart: <CheckBox> was added (line 3)", StringComparison.Ordinal));

        await model.RestartForHotReloadCommand.ExecuteAsync(null);
        Assert.Equal((false, (int?)123), Assert.Single(host.Restarts));
    }

    [Fact]
    public async Task HotReloadReportsARejectedValueAndTriesItAgainOnTheNextEdit()
    {
        var (session, host, document, edits) = HotReloadSetup(request => new(request.OperationId, "Rejected", Error: "Enter four numbers or fewer."));
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);

        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"1,2,3,4,5\"", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadStatus.Contains("not applied", StringComparison.Ordinal));
        Assert.Contains("Enter four numbers or fewer.", model.HotReloadStatus, StringComparison.Ordinal);
        Assert.Equal(2, edits.Count); // Both instances were asked, and both refused it, so it is not recorded as applied.
        Assert.StartsWith("XAML Hot Reload: 1 change not applied: ", model.HotReloadStatus, StringComparison.Ordinal);

        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => edits.Count == 4);
    }

    [Theory]
    [InlineData("first")]
    [InlineData("second")]
    public async Task HotReloadKeepsAValueOneInstanceTookWhenAnotherRefusesItAndRestoresItOnUndo(string refusing)
    {
        var (session, host, document, edits) = HotReloadSetup(request => new(request.OperationId, request.Reset ? "Reset" : "Applied",
            MarginElement(new(request.Revision, request.NodeId), 1)));
        // The refusing instance's Margin is animated: the agent offers no edit token for it.
        session.Inspect = request => Task.FromResult(request.NodeId != refusing ? MarginElement(request) : new InspectionElement(request.Revision, request.NodeId,
            [new("Margin", "System.Windows.FrameworkElement", "PresentationFramework", "System.Windows.Thickness", "4,4,4,4", "Animation", false, true, false,
                PropertyId: "margin", CanEdit: false, EditUnavailableReason: "The property is animated.")], null, true));
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);
        string taking = refusing == "first" ? "second" : "first";

        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"8,2\"", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadStatus.Contains("applied", StringComparison.Ordinal));
        // Whichever instance refuses, the other one is asked and takes the value.
        var set = Assert.Single(edits);
        Assert.Equal((taking, false), (set.NodeId, set.Reset));
        string saved = model.HotReloadStatus;
        Assert.Equal("XAML Hot Reload: 1 change applied · 1 change not applied: Margin = \"8,2\" on Button \"Save\" (1 of 2 instances): The property is animated.", saved);
        Assert.Contains(host.Output, line => line == "XAML Hot Reload · MainWindow.xaml: applied Margin = \"8,2\" on Button \"Save\" (1 of 2 instances) · "
            + "not applied: Margin = \"8,2\" on Button \"Save\" (1 of 2 instances): The property is animated.");

        // Undone: the instance that took the value is restored; the one that refused it has nothing to restore and is not reported.
        document.Content = LaunchXaml;
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadStatus != saved);
        Assert.Equal(2, edits.Count);
        var reset = edits.Last();
        Assert.Equal((taking, true), (reset.NodeId, reset.Reset));
        Assert.Equal("XAML Hot Reload: 1 change applied", model.HotReloadStatus);
    }

    [Fact]
    public async Task HotReloadKeepsAnUnconfirmedChangeForCheckEditOutcomeAndNeverSendsItAgain()
    {
        var (session, host, document, edits) = HotReloadSetup(request => request.Reset
            ? new(request.OperationId, "Reset", MarginElement(new(request.Revision, request.NodeId), 2))
            : new(request.OperationId, "Unknown", Error: "The property callback started but has not confirmed its outcome."));
        var checks = new ConcurrentQueue<string>();
        bool confirmed = false;
        session.EditStatus = request =>
        {
            checks.Enqueue(request.OperationId);
            return Task.FromResult(new InspectionPropertyEditResult(request.OperationId, confirmed ? "Applied" : "Unknown"));
        };
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false, HotReloadOutcomeDelay = TimeSpan.Zero };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);

        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"8,2\"", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadStatus.Contains("not confirmed it yet", StringComparison.Ordinal));
        // Asked about again under its own operation id, never sent again; nothing else is sent while its outcome is unknown.
        var sent = Assert.Single(edits);
        Assert.Equal(InspectionViewModel.HotReloadOutcomeChecks, checks.Count);
        Assert.All(checks, id => Assert.Equal(sent.OperationId, id));
        Assert.Equal("XAML Hot Reload: 1 change not applied: Margin = \"8,2\" on Button \"Save\" (1 of 2 instances): the running app has not confirmed it yet, "
            + "so it may show once the app catches up. Check its outcome in Properties before the next edit; 1 more instance was not asked", model.HotReloadStatus);
        Assert.True(model.CheckEditOutcomeCommand.CanExecute(null));

        // The next edit waits for that outcome, as a Try value with an unknown outcome makes it.
        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"12\"", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadStatus.Contains("unknown outcome", StringComparison.Ordinal));
        Assert.Single(edits);

        // Checked in Properties: it was applied. Undoing the edit restores the value, because it was recorded.
        confirmed = true;
        await model.CheckEditOutcomeCommand.ExecuteAsync(null);
        Assert.False(model.CheckEditOutcomeCommand.CanExecute(null));
        document.Content = LaunchXaml;
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => edits.Count == 3);
        Assert.All(edits.Skip(1), edit => Assert.True(edit.Reset));
        Assert.Equal(["first", "second"], edits.Skip(1).Select(edit => edit.NodeId).Order().ToArray());
    }

    [Fact]
    public async Task HotReloadCountsAnUnknownAnswerTheAppLaterConfirmsAsApplied()
    {
        var (session, host, document, edits) = HotReloadSetup(request => new(request.OperationId, "Unknown"));
        var checks = new ConcurrentQueue<string>();
        session.EditStatus = request =>
        {
            checks.Enqueue(request.OperationId);
            return Task.FromResult(new InspectionPropertyEditResult(request.OperationId, "Applied"));
        };
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false, HotReloadOutcomeDelay = TimeSpan.Zero };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);

        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"8,2\"", StringComparison.Ordinal);
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadStatus.Contains("applied", StringComparison.Ordinal));
        Assert.Equal("XAML Hot Reload: 1 change applied", model.HotReloadStatus);
        Assert.Equal(edits.Select(edit => edit.OperationId).Order().ToArray(), checks.Order().ToArray());
        Assert.Equal(2, edits.Count);
        Assert.False(model.CheckEditOutcomeCommand.CanExecute(null));
    }

    [Fact]
    public async Task HotReloadFollowsDocumentsOnlyWhileASessionRunsAndTheToggleIsOn()
    {
        var (session, host, document, edits) = HotReloadSetup();
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        model.AttachHotReloadHost(host);
        Assert.Equal(0, host.Watches);

        await model.AttachAsync(session);
        Assert.Equal(1, host.Watches);
        model.XamlHotReload = false;
        Assert.Equal(0, host.Watches);
        model.XamlHotReload = true;
        Assert.Equal(1, host.Watches);

        await model.DisconnectCommand.ExecuteAsync(null);
        Assert.Equal(0, host.Watches);
        Assert.Equal("", model.HotReloadStatus);
        Assert.Empty(edits);
    }

    [Fact]
    public async Task HotReloadSaysWhyItIsOffWhenTheBuildWasNotCaptured()
    {
        var (session, host, _, _) = HotReloadSetup();
        host.Sources.Clear();
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);
        Assert.Equal(0, host.Watches);
        Assert.Contains("Verify source on build", model.HotReloadStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HotReloadDoesNotGuessTheLaunchTextOfAFileSavedBeforeItWasSeen()
    {
        var (session, host, document, edits) = HotReloadSetup();
        host.Open.Clear();
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        model.AttachHotReloadHost(host);
        await model.AttachAsync(session);

        // Opened only after it was saved with other text: its disk hash no longer proves what the build read.
        document.Content = LaunchXaml.Replace("Margin=\"4\"", "Margin=\"9\"", StringComparison.Ordinal);
        document.MarkSaved("CHANGED");
        host.Open.Add(document);
        host.Raise(document, XamlDocumentEvent.Saved);
        await WaitForHotReloadAsync(() => model.HotReloadNeedsRestart);
        Assert.Empty(edits);
        Assert.Contains("was saved before XAML Hot Reload read the version the app was built from", model.HotReloadStatus, StringComparison.Ordinal);
    }

    private static async Task WaitForHotReloadAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }

    private sealed class HotReloadHostStub : IXamlHotReloadHost
    {
        private readonly object _gate = new();
        private Action<DocumentState, XamlDocumentEvent>? _watcher;
        public List<XamlBuildSource> Sources { get; } = [];
        public List<DocumentState> Open { get; } = [];
        private readonly List<string> _output = [];

        public string[] Output
        {
            get
            {
                lock (_gate) return [.. _output];
            }
        }

        public List<(bool Debug, int? ProcessId)> Restarts { get; } = [];
        public int Watches { get; private set; }
        public IReadOnlyList<XamlBuildSource> HotReloadSources => Sources;

        public Task<XamlBuildSource?> ResolveHotReloadSourceAsync(InspectionSourceHint hint, InspectionModuleCatalog modules, CancellationToken cancellationToken) =>
            Task.FromResult(hint.Uri.EndsWith("MainWindow.xaml", StringComparison.Ordinal) ? Sources.FirstOrDefault() : null);

        public IDisposable WatchXamlDocuments(Action<DocumentState, XamlDocumentEvent> changed)
        {
            Watches++;
            _watcher = changed;
            foreach (var document in Open) changed(document, XamlDocumentEvent.Opened);
            return new Watch(this);
        }

        public DocumentState? FindOpenDocument(string path) => Open.FirstOrDefault(document => string.Equals(document.Path, path, StringComparison.OrdinalIgnoreCase));

        public void AppendHotReloadOutput(string line)
        {
            lock (_gate) _output.Add(line);
        }

        public Task RestartWithInspectionAsync(bool debug, int? processId)
        {
            Restarts.Add((debug, processId));
            return Task.CompletedTask;
        }

        public void Raise(DocumentState document, XamlDocumentEvent change) => _watcher?.Invoke(document, change);

        private sealed class Watch(HotReloadHostStub owner) : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                owner.Watches--;
                owner._watcher = null;
            }
        }
    }
}
