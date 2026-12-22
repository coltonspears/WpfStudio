using System.Windows.Threading;
using WpfStudio.App.Features.Inspection;
using WpfStudio.App.Features.UiTestRecord;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Core.UiTestRecord;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Inspection;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Build › Record UI test… over a fake inspected app: steps arriving from the app's connection thread, editing them, checks, AutomationIds,
/// the recording kept for the solution, and Generate. Each test runs on a dispatcher thread, as the view model does in the app, and waits
/// for conditions with a deadline.
/// </summary>
public sealed class UiTestRecordViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wpfstudio-uitest-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string Solution => Path.Combine(_root, "Shop.sln");
    private WorkspaceStateStore<UiTestRecordSavedState> Store() => new("uitest-record", Path.Combine(_root, "data"));

    private UiTestRecordViewModel Create(FakeHost host, WorkspaceStateStore<UiTestRecordSavedState>? store = null) =>
        new(host, new UiDispatcher(Dispatcher.CurrentDispatcher), store ?? Store());

    private FakeHost Host(FakeSession? session = null) => new(_root) { Session = session, WorkspacePath = Solution };

    private static UiTestRecordStep Step(long sequence, string kind, string locator, string? value = null, string? controlType = "Button",
        InspectionSourceHint? source = null, string? elementType = "System.Windows.Controls.Button")
    {
        bool strong = locator.StartsWith('#');
        var target = strong ? new UiTestRecordLocator(UiTestRecordLocatorKinds.AutomationId, UiTestRecordStrengths.Strong, locator[1..], controlType)
            : new UiTestRecordLocator(UiTestRecordLocatorKinds.Text, UiTestRecordStrengths.Weak, locator, controlType, Note: "The visible text can change.");
        return new(sequence, kind, target, elementType, value, Window: new("Shop", "MainWindow"), Source: source, Time: DateTimeOffset.UtcNow);
    }

    [Fact]
    public Task StepsFromTheAppAreAddedInOrderOnceEachAndKeptForTheSolution() => OnUiThreadAsync(async () =>
    {
        var session = new FakeSession { Recording = 7 };
        var host = Host(session);
        var store = Store();
        var model = Create(host, store);
        await model.OpenAsync();
        Assert.True(model.IsConnected);
        Assert.False(model.NeedsApp);

        await model.RecordCommand.ExecuteAsync(null);
        Assert.True(model.IsRecording);
        Assert.Equal(1, session.Handlers);
        // The app sends steps on the connection's thread; the list changes on the UI thread.
        await Task.Run(() => session.Send(7, Step(1, UiTestRecordKinds.Type, "#NameBox", "Ada", "Edit", elementType: "System.Windows.Controls.TextBox"),
            Step(2, UiTestRecordKinds.Secret, "#PinBox", controlType: "Edit", elementType: "System.Windows.Controls.PasswordBox")));
        await UntilAsync(() => model.Steps.Count == 2);
        await Task.Run(() => session.Send(7, Step(2, UiTestRecordKinds.Secret, "#PinBox", controlType: "Edit"), Step(3, UiTestRecordKinds.Click, "Save")));
        await Task.Run(() => session.Send(6, Step(9, UiTestRecordKinds.Click, "#FromAnEarlierRecording")));
        await UntilAsync(() => model.Steps.Count == 3);

        session.StopSteps = [Step(3, UiTestRecordKinds.Click, "Save"), Step(4, UiTestRecordKinds.Type, "#NoteBox", "Leave at the door", "Edit")];
        await model.StopCommand.ExecuteAsync(null);
        Assert.False(model.IsRecording);
        Assert.Equal(0, session.Handlers);
        Assert.Equal([1, 2, 3, 4], model.Steps.Select(row => row.Number));
        Assert.Equal(["Type 'Ada' into 'NameBox'", "Type the password from UITEST_PIN_BOX into 'PinBox'", "Click button 'Save'", "Type 'Leave at the door' into 'NoteBox'"],
            model.Steps.Select(row => row.Description));
        var secret = model.Steps[1];
        Assert.True(secret.IsSecret);
        Assert.Equal("UITEST_PIN_BOX", secret.Variable);
        Assert.Null(secret.Step.Value);
        Assert.True(model.Steps[2].IsWeak);
        Assert.Equal("4 steps · 1 weak", model.SummaryText);

        // A late step of the stopped recording changes nothing.
        session.Send(7, Step(5, UiTestRecordKinds.Click, "#Late"));
        secret.Variable = "SHOP_PIN";
        model.CloseCommand.Execute(null);
        Assert.False(model.IsOpen);
        Assert.Equal([true, false], host.OpenChanges);

        // Saving does not hold up the UI thread; the file has the last change once it is written.
        await UntilAsync(() => SavedText().Contains("SHOP_PIN", StringComparison.Ordinal));
        var reopened = Create(Host(), store);
        await reopened.OpenAsync();
        Assert.Equal(model.Steps.Select(row => row.Description), reopened.Steps.Select(row => row.Description));
        Assert.Equal("SHOP_PIN", reopened.Steps[1].Variable);
        Assert.True(reopened.NeedsApp);
        Assert.False(reopened.RecordCommand.CanExecute(null));
    });

    [Fact]
    public Task StepsSentBeforeTheAppAnswersStartAreKeptAndRecordingResumesAfterTheList() => OnUiThreadAsync(async () =>
    {
        var session = new FakeSession { Recording = 3 };
        session.WhileStarting = () => session.Send(3, Step(1, UiTestRecordKinds.Click, "#First"));
        var host = Host(session);
        var model = Create(host);
        await model.OpenAsync();
        await model.RecordCommand.ExecuteAsync(null);
        await UntilAsync(() => model.Steps.Count == 1);
        await model.StopCommand.ExecuteAsync(null);
        Assert.Equal(UiTestRecordProtocol.MaximumSteps, session.StartRequests[0].MaximumSteps);

        // Recording again adds after the steps there are, and asks the app for no more than fit.
        session.Recording = 4;
        session.WhileStarting = null;
        await model.RecordCommand.ExecuteAsync(null);
        await Task.Run(() => session.Send(4, Step(1, UiTestRecordKinds.Click, "#Second")));
        await UntilAsync(() => model.Steps.Count == 2);
        Assert.Equal(UiTestRecordProtocol.MaximumSteps - 1, session.StartRequests[1].MaximumSteps);
        Assert.Equal(["Click button 'First'", "Click button 'Second'"], model.Steps.Select(row => row.Description));

        // An app that goes away ends the recording and keeps its steps.
        host.Session = null;
        model.ConnectionChanged();
        Assert.False(model.IsRecording);
        Assert.Contains("recording stopped", model.StatusText, StringComparison.Ordinal);
        Assert.Equal(0, session.Handlers);
        Assert.Equal(2, model.Steps.Count);
        Assert.True(model.NeedsApp);
    });

    [Fact]
    public Task StepsCanBeMovedDeletedAndCheckedWithTheElementsStateNow() => OnUiThreadAsync(async () =>
    {
        var session = new FakeSession { Recording = 1 };
        var host = Host(session);
        var model = Create(host);
        await model.OpenAsync();
        await model.RecordCommand.ExecuteAsync(null);
        await Task.Run(() => session.Send(1, Step(1, UiTestRecordKinds.Click, "#Open"), Step(2, UiTestRecordKinds.Click, "#Add"), Step(3, UiTestRecordKinds.Click, "#Save")));
        await UntilAsync(() => model.Steps.Count == 3);
        await model.StopCommand.ExecuteAsync(null);

        model.SelectedStep = model.Steps[2];
        Assert.False(model.MoveDownCommand.CanExecute(null));
        model.MoveUpCommand.Execute(null);
        Assert.Equal(["Open", "Save", "Add"], model.Steps.Select(row => row.Step.Target.Value));
        Assert.Equal([1, 2, 3], model.Steps.Select(row => row.Number));
        model.SelectedStep = model.Steps[0];
        model.DeleteStepCommand.Execute(null);
        Assert.Equal(["Save", "Add"], model.Steps.Select(row => row.Step.Target.Value));
        Assert.Equal("Save", model.SelectedStep?.Step.Target.Value);

        // Add check: the element clicked in the app, described as it is now.
        host.Pick = new("node-7", "");
        session.Describe = new(true, Target: new(UiTestRecordLocatorKinds.AutomationId, UiTestRecordStrengths.Strong, "OrderList", "List"),
            ElementType: "System.Windows.Controls.ListBox", Window: new("Shop", "MainWindow"), Text: "Tea", IsEnabled: true, IsVisible: true, ItemCount: 3);
        await model.AddCheckCommand.ExecuteAsync(null);
        Assert.Equal("node-7", session.Described);
        var draft = model.CheckDraft!;
        Assert.Equal([UiTestRecordChecks.TextEquals, UiTestRecordChecks.ItemCount, UiTestRecordChecks.IsEnabled, UiTestRecordChecks.IsVisible], draft.Checks.Select(check => check.Check));
        Assert.Equal("Tea", draft.ExpectedText);
        draft.SelectedCheck = draft.Checks[1];
        Assert.True(draft.IsCount);
        Assert.Equal(3, draft.ExpectedCount);
        draft.ExpectedCount = -1;
        Assert.NotNull(draft.Problem);
        draft.ExpectedCount = 4;
        draft.SelectedCheck = draft.Checks[2];
        Assert.Equal("enabled", draft.SelectedFlag?.Label);
        draft.SelectedFlag = draft.FlagChoices[1];
        model.ConfirmCheckCommand.Execute(null);
        Assert.Null(model.CheckDraft);
        Assert.Equal(["Click button 'Save'", "Check that 'OrderList' is disabled", "Click button 'Add'"], model.Steps.Select(row => row.Description));
        Assert.Same(model.Steps[1], model.SelectedStep);

        // A pick the user cancels in the app adds nothing.
        host.Pick = new(null, "No element was picked.");
        await model.AddCheckCommand.ExecuteAsync(null);
        Assert.Null(model.CheckDraft);
        Assert.Equal("No element was picked.", model.StatusText);
        Assert.Equal(3, model.Steps.Count);
    });

    [Fact]
    public Task AnAutomationIdWrittenToXamlMakesEveryStepOnThatElementStrong() => OnUiThreadAsync(async () =>
    {
        var source = new InspectionSourceHint("file:///C:/Shop/MainWindow.xaml", 12, 9);
        var session = new FakeSession { Recording = 1 };
        var host = Host(session);
        var model = Create(host);
        await model.OpenAsync();
        await model.RecordCommand.ExecuteAsync(null);
        await Task.Run(() => session.Send(1, Step(1, UiTestRecordKinds.Click, "Save", source: source), Step(2, UiTestRecordKinds.Click, "Cancel"),
            Step(3, UiTestRecordKinds.Click, "Save", source: source)));
        await UntilAsync(() => model.Steps.Count == 3);
        await model.StopCommand.ExecuteAsync(null);

        model.SelectedStep = model.Steps[1];
        Assert.False(model.AddAutomationIdCommand.CanExecute(null));
        model.SelectedStep = model.Steps[0];
        Assert.Equal("MainWindow.xaml, line 12", model.Steps[0].SourceText);
        model.AddAutomationIdCommand.Execute(null);
        Assert.Equal("SaveButton", model.AutomationIdText);
        model.AutomationIdText = "Save Button";
        Assert.False(model.ConfirmAutomationIdCommand.CanExecute(null));
        model.AutomationIdText = "SaveOrderButton";

        host.IdOutcome = new(false, "The XAML file changed after this application was built.");
        await model.ConfirmAutomationIdCommand.ExecuteAsync(null);
        Assert.Equal("The XAML file changed after this application was built.", model.StatusText);
        Assert.True(model.Steps[0].IsWeak);

        host.IdOutcome = new(true, "Written.");
        await model.ConfirmAutomationIdCommand.ExecuteAsync(null);
        Assert.Null(model.IdStep);
        Assert.Equal([("SaveOrderButton", source)], host.IdsWritten.Select(call => (call.Id, call.Step.Source!)));
        Assert.Equal(["AutomationId SaveOrderButton", "the text 'Cancel' of a Button. The visible text can change.", "AutomationId SaveOrderButton"],
            model.Steps.Select(row => UiTestRecordDescriptions.Locator(row.Step.Target)));
        Assert.Equal([false, true, false], model.Steps.Select(row => row.IsWeak));
    });

    [Fact]
    public Task GenerateWritesANewFileInTheChosenTestProjectAndSaysWhatTheProjectLacks() => OnUiThreadAsync(async () =>
    {
        var session = new FakeSession { Recording = 1 };
        var host = Host(session);
        string projectPath = Path.Combine(_root, "Shop.Tests", "Shop.Tests.csproj");
        host.Projects.Add(new("Shop.Tests", projectPath, UiTestRecordTestFramework.NUnit, ReferencesFlaUI: false, HasWindowsDesktop: true, "Shop.Tests"));
        host.App = new(Path.Combine(_root, "Shop", "bin", "Shop.exe"), "Shop");
        var model = Create(host);
        await model.OpenAsync();
        Assert.False(model.GenerateCommand.CanExecute(null));
        await model.RecordCommand.ExecuteAsync(null);
        await Task.Run(() => session.Send(1, Step(1, UiTestRecordKinds.Type, "#NameBox", "Ada", "Edit"), Step(2, UiTestRecordKinds.Secret, "#PinBox", controlType: "Edit")));
        await UntilAsync(() => model.Steps.Count == 2);
        Assert.False(model.GenerateCommand.CanExecute(null));
        await model.StopCommand.ExecuteAsync(null);

        Assert.Equal("Shop.Tests", model.SelectedTestProject?.Name);
        Assert.Contains("FlaUI.UIA3", model.PackageNotice, StringComparison.Ordinal);
        Assert.True(model.CanOpenPackage);
        await model.OpenPackageCommand.ExecuteAsync(null);
        Assert.Equal([(projectPath, "FlaUI.UIA3")], host.PackagesOpened);
        Assert.False(model.IsOpen);
        await model.OpenAsync();
        model.SelectedDriver = model.Drivers[1];
        Assert.Null(model.PackageNotice);

        model.ClassName = "class";
        Assert.Contains("keyword", model.NamesProblem, StringComparison.Ordinal);
        Assert.False(model.GenerateCommand.CanExecute(null));
        model.ClassName = "CheckoutTests";
        model.MethodName = "CheckoutTests";
        Assert.False(model.GenerateCommand.CanExecute(null));
        model.MethodName = "FillsTheForm";
        Assert.Equal("Creates CheckoutTests.cs in Shop.Tests, in namespace Shop.Tests.", model.TargetText);

        model.Steps[1].Variable = "1PIN";
        Assert.NotNull(model.Steps[1].VariableProblem);
        await model.GenerateCommand.ExecuteAsync(null);
        Assert.Empty(host.Created);
        Assert.StartsWith("Step 2:", model.StatusText, StringComparison.Ordinal);
        model.Steps[1].Variable = "SHOP_PIN";

        host.ClassProblem = "Orders.cs already declares a type named CheckoutTests. Choose another class name.";
        await model.GenerateCommand.ExecuteAsync(null);
        Assert.Empty(host.Created);
        Assert.Equal(host.ClassProblem, model.StatusText);
        host.ClassProblem = null;

        await model.GenerateCommand.ExecuteAsync(null);
        var (path, text) = Assert.Single(host.Created);
        Assert.Equal(Path.Combine(_root, "Shop.Tests", "CheckoutTests.cs"), path);
        Assert.Contains("namespace Shop.Tests;", text, StringComparison.Ordinal);
        Assert.Contains("public class CheckoutTests", text, StringComparison.Ordinal);
        Assert.Contains("[Test]", text, StringComparison.Ordinal);
        Assert.Contains("SHOP_PIN", text, StringComparison.Ordinal);
        Assert.Contains("System.Windows.Automation", text, StringComparison.Ordinal);
        Assert.False(model.IsOpen);
        Assert.Equal(["Created."], host.Statuses);
    });

    [Fact]
    public Task WithoutAnAppItOffersToStartOneAndTellsTheAgentWhy() => OnUiThreadAsync(async () =>
    {
        var host = Host();
        var model = Create(host);
        await model.OpenAsync();
        Assert.True(model.NeedsApp);
        Assert.False(model.RecordCommand.CanExecute(null));
        Assert.False(model.AddCheckCommand.CanExecute(null));
        Assert.StartsWith("No app is running with inspection", model.ConnectionText, StringComparison.Ordinal);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => model.StartRecordingAsync());
        Assert.Contains("Run with XAML inspection", error.Message, StringComparison.Ordinal);

        var session = new FakeSession { Recording = 1 };
        host.OnStart = () => host.Session = session;
        await model.StartAppCommand.ExecuteAsync(null);
        Assert.Equal(1, host.Starts);
        Assert.True(model.IsConnected);
        Assert.Equal("Recording. Use the app; each step is added to the list as it happens. Stop when you are done.", await model.StartRecordingAsync());
        Assert.StartsWith("Already recording", await model.StartRecordingAsync(), StringComparison.Ordinal);

        session.Paused = true;
        model.ConnectionChanged();
        Assert.True(model.IsRecording);
        Assert.False(model.IsConnected);
        Assert.Contains("stopped in the debugger", model.ConnectionText, StringComparison.Ordinal);

        var old = new FakeSession { Capabilities = [] };
        host.Session = old;
        model.ConnectionChanged();
        Assert.False(model.IsRecording);
        Assert.Contains("cannot record", model.ConnectionText, StringComparison.Ordinal);

        Assert.Equal("The solution has no xUnit, NUnit or MSTest project.", (await Assert.ThrowsAsync<InvalidOperationException>(() => model.GenerateContextAsync("Missing"))).Message);
        var defaults = await model.GenerateContextAsync(null);
        Assert.Equal((null, "App.UiTests", UiTestRecordTestFramework.XUnit), (defaults.Project, defaults.Namespace, defaults.Framework));
        host.Projects.Add(new("Shop.Tests", Path.Combine(_root, "Shop.Tests", "Shop.Tests.csproj"), UiTestRecordTestFramework.MSTest, true, false, "Shop.Tests"));
        Assert.Equal("No test project is named 'Missing'. The solution's test projects are: Shop.Tests.",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => model.GenerateContextAsync("Missing"))).Message);
        var context = await model.GenerateContextAsync("shop.tests.csproj");
        Assert.Equal(("Shop.Tests", UiTestRecordTestFramework.MSTest, true), (context.Project, context.Framework, context.ReferencesFlaUI));
    });

    [Fact]
    public Task TheShellRecordsForAgentsOnlyWithAnAppAndOpensTheOverlayFromItsCommand() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var agent = (IUiTestRecordAgentShell)test.Shell;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => agent.StartUiTestRecordingForAgentAsync(false, CancellationToken.None));
        Assert.Contains("No app is running with inspection", error.Message, StringComparison.Ordinal);
        Assert.Empty((await agent.UiTestStepsForAgentAsync(CancellationToken.None)).Steps);
        await Assert.ThrowsAsync<InvalidOperationException>(() => agent.StopUiTestRecordingForAgentAsync(CancellationToken.None));
        Assert.NotNull(test.Shell.UiTestRecord);
        Assert.False(test.Shell.UiTestRecord!.IsOpen);

        await test.Shell.OpenUiTestRecordCommand.ExecuteAsync(null);
        Assert.True(test.Shell.UiTestRecord.IsOpen);
        Assert.True(test.Shell.UiTestRecord.NeedsApp);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        test.Shell.UiTestRecord.CloseCommand.Execute(null);
        Assert.False(test.Shell.UiTestRecord.IsOpen);
    });

    /// <summary>What the store has written for the solution so far; empty before the first save.</summary>
    private string SavedText()
    {
        string folder = Path.Combine(_root, "data", "uitest-record");
        return Directory.Exists(folder) ? string.Concat(Directory.GetFiles(folder, "*.json").Select(ReadSharingDeletion)) : "";
    }

    /// <summary>
    /// Reads a file the store may be replacing at that moment. The store moves a new file over the old one, which holds the
    /// file open with delete access for an instant; <see cref="File.ReadAllText(string)"/> does not share deletion and fails then.
    /// </summary>
    private static string ReadSharingDeletion(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition());
    }

    /// <summary>Runs a test on its own dispatcher thread, where the view model's awaits and posts come back as they do on the app's UI thread.</summary>
    private static Task OnUiThreadAsync(Func<Task> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await test(); completion.SetResult(); }
                catch (Exception exception) { completion.SetException(exception); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }

    private sealed class FakeHost(string root) : IUiTestRecordHost
    {
        private readonly CancellationTokenSource _life = new();
        public IInspectionSession? Session { get; set; }
        public string? WorkspacePath { get; set; }
        public UiTestRecordApp? App { get; set; }
        public List<UiTestRecordTestProject> Projects { get; } = [];
        public Action? OnStart { get; set; }
        public int Starts { get; private set; }
        public UiTestRecordPick Pick { get; set; } = new(null, "No element was picked.");
        public UiTestRecordOutcome IdOutcome { get; set; } = new(true, "Written.");
        public List<(UiTestRecordStep Step, string Id)> IdsWritten { get; } = [];
        public string? ClassProblem { get; set; }
        public List<(string Path, string Text)> Created { get; } = [];
        public List<(string Project, string Package)> PackagesOpened { get; } = [];
        public List<string> Statuses { get; } = [];
        public List<bool> OpenChanges { get; } = [];

        public IInspectionSession? UiTestSession => Session;
        public string? UiTestWorkspacePath => WorkspacePath;
        public UiTestRecordApp? UiTestApp() => App ?? new(Path.Combine(root, "App.exe"), "App");
        public Task<IReadOnlyList<UiTestRecordTestProject>> UiTestProjectsAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<UiTestRecordTestProject>>([.. Projects]);
        public Task StartUiTestAppAsync() { Starts++; OnStart?.Invoke(); return Task.CompletedTask; }
        public Task<UiTestRecordPick> PickUiTestElementAsync(CancellationToken token) => Task.FromResult(Pick);
        public Task<UiTestRecordOutcome> AddUiTestAutomationIdAsync(UiTestRecordStep step, string automationId, CancellationToken token)
        {
            if (IdOutcome.Success) IdsWritten.Add((step, automationId));
            return Task.FromResult(IdOutcome);
        }
        public Task<string?> UiTestClassProblemAsync(UiTestRecordTestProject project, string className, string file, CancellationToken token) => Task.FromResult(ClassProblem);
        public Task<UiTestRecordOutcome> CreateUiTestFileAsync(string path, string text)
        {
            Created.Add((path, text));
            return Task.FromResult(new UiTestRecordOutcome(true, "Created."));
        }
        public Task OpenUiTestPackageAsync(string projectPath, string package) { PackagesOpened.Add((projectPath, package)); return Task.CompletedTask; }
        public CancellationToken UiTestLifetime => _life.Token;
        public void ShowUiTestStatus(string status) => Statuses.Add(status);
        public void UiTestRecordOpenChanged(bool isOpen) => OpenChanges.Add(isOpen);
        public void ReportUiTestFault(Exception fault) => throw new InvalidOperationException("A background fault was reported.", fault);
    }

    /// <summary>An inspected app that records: it answers Start and Stop and sends steps when the test says.</summary>
    private sealed class FakeSession : IInspectionSession
    {
        private Action<UiTestRecordStepNotification>? _steps;
        public IReadOnlyList<string> Capabilities { get; set; } = ["tree", "pick", "modules", UiTestRecordProtocol.Capability];
        public long Recording { get; set; }
        public bool Paused { get; set; }
        public Action? WhileStarting { get; set; }
        public List<UiTestRecordStartRequest> StartRequests { get; } = [];
        public IReadOnlyList<UiTestRecordStep> StopSteps { get; set; } = [];
        public UiTestRecordElementState Describe { get; set; } = new(false, "Nothing to describe.");
        public string? Described { get; private set; }
        public int Handlers => _steps?.GetInvocationList().Length ?? 0;

        public void Send(long recording, params UiTestRecordStep[] steps) => _steps?.Invoke(new(recording, steps));

        public InspectionHello? Hello => new(1, "test", 42, "10.0", "1.0", Capabilities);
        public bool IsConnected => true;
        public bool IsDebuggerPaused => Paused;
        public string Status => "Connected";
        public event Action? StateChanged { add { } remove { } }
        public event Action<UiTestRecordStepNotification>? UiTestStepsRecorded { add => _steps += value; remove => _steps -= value; }

        public async Task<UiTestRecordState> StartUiTestRecordingAsync(UiTestRecordStartRequest request, CancellationToken cancellationToken = default)
        {
            StartRequests.Add(request);
            if (WhileStarting is { } starting)
            {
                // Steps the app sends before its answer reaches the IDE.
                starting();
                await Task.Delay(50, cancellationToken);
            }
            return new UiTestRecordState(true, Recording, 0, false);
        }

        public Task<UiTestRecordState> StopUiTestRecordingAsync(UiTestRecordStopRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new UiTestRecordState(false, Recording, StopSteps.Count, false, null, StopSteps));

        public Task<UiTestRecordElementState> DescribeUiTestElementAsync(UiTestRecordDescribeRequest request, CancellationToken cancellationToken = default)
        {
            Described = request.NodeId;
            return Task.FromResult(Describe);
        }

        public Task<InspectionHello> WaitForConnectionAsync(CancellationToken cancellationToken = default) => Task.FromResult(Hello!);
        public Task<InspectionTree> SnapshotAsync(InspectionTreeRequest? request = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionElement> InspectAsync(InspectionNodeRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionModuleCatalog> GetModulesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionPickState> SetPickingAsync(InspectionPickRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionHighlightResult> HighlightAsync(InspectionHighlightRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionPropertyValidation> ValidatePropertyAsync(InspectionPropertyEdit request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionSourcePropertyResult> ValidateSourcePropertyAsync(InspectionSourcePropertyRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionPropertyEditResult> SetPropertyAsync(InspectionPropertyEdit request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InspectionPropertyEditResult> GetEditStatusAsync(InspectionEditStatusRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void SetDebuggerPaused(bool paused) => Paused = paused;
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
