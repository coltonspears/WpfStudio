using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Showcase;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.Wpf.Usage;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Shell.Tests;

/// <summary>A view in a window of its own, against a preview client that draws nothing and records what it is told.</summary>
public sealed class ShowcaseViewModelTests : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("wpfstudio-showcase-").FullName;
    private readonly StrongReferenceMessenger _messenger = new();
    private readonly Preview _preview = new();
    private readonly Host _host;
    private readonly ShowcaseViewModel _showcase;
    private string ViewPath => Path.Combine(_root, "Shop", "OrderView.xaml");

    public ShowcaseViewModelTests()
    {
        _host = new Host(_root);
        _showcase = Create();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _showcase.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private ShowcaseViewModel Create() => new(_host, ViewPath, _preview, new Narrator(), new InlineDispatcher(), _messenger);
    private UsageFiles Files(string name) => UsageFiles.For(_root, name);

    [Fact]
    public async Task TheViewIsShownAsTheDesignerShowsItAtTwiceItsPixels()
    {
        await _showcase.OpenAsync();
        var request = Assert.Single(_preview.Requests);
        Assert.Equal((ViewPath, Host.View, 800d, 600d, 2d), (request.Path, request.Text, request.Width, request.Height, request.Variant!.Scale));
        // The picture has 400 by 200 pixels.
        Assert.Equal((200d, 100d), (_showcase.ContentWidth, _showcase.ContentHeight));
        Assert.Equal((200d, 100d), (_showcase.ViewWidth, _showcase.ViewHeight));
        Assert.Equal("Order view", _showcase.Title);
        Assert.Null(_showcase.Problem);
        Assert.True(_showcase.CopyPictureCommand.CanExecute(null));
    }

    [Fact]
    public async Task ASizeTheUserChoosesIsKept()
    {
        await _showcase.OpenAsync();
        _showcase.ViewWidth = 640;
        await UntilAsync(() => _preview.Requests.Count == 2 && !_showcase.IsBusy);
        Assert.Equal((640d, 100d, false), (_preview.Requests[1].Width, _preview.Requests[1].Height, _preview.Requests[1].SizeToRoot));
        Assert.Equal(640, _showcase.ViewWidth);
    }

    [Fact]
    public async Task AControlIsShownInItsSampleMarkup()
    {
        await _showcase.OpenAsync();
        _showcase.Subject = _showcase.Subjects[1];
        await UntilAsync(() => _preview.Requests.Count == 2 && !_showcase.IsBusy);
        Assert.Equal("<c:Rating />", _showcase.Sample);
        var request = _preview.Requests[1];
        Assert.Equal(Path.Combine(_root, "Shop", "Rating.sample.xaml"), request.Path);
        Assert.Equal(UsageMarkup.Page("<c:Rating />", "Shop.Controls"), request.Text);
        Assert.Null(request.Scenario);

        _showcase.Sample = "<c:Rating";
        await _showcase.RefreshCommand.ExecuteAsync(null);
        Assert.StartsWith("The sample markup is not well-formed", _showcase.Problem, StringComparison.Ordinal);
        Assert.False(_showcase.CopyPictureCommand.CanExecute(null));
        _showcase.Sample = "<c:Rating Value='3' />";
        await _showcase.RefreshCommand.ExecuteAsync(null);
        Assert.Null(_showcase.Problem);
    }

    [Fact]
    public async Task AViewThatCannotBeDrawnSaysWhy()
    {
        _preview.Failure = "Unknown element Ratin.";
        await _showcase.OpenAsync();
        Assert.Equal("Unknown element Ratin.", _showcase.Problem);
        Assert.False(_showcase.ToggleRecordingCommand.CanExecute(null));
        Assert.False(_showcase.IsBusy);
    }

    [Fact]
    public async Task TheVideoIsMadeWithItsScriptAndItsPage()
    {
        var published = new List<string>();
        _messenger.Register<List<string>, UsagePublishedMessage>(published, static (list, message) => list.Add(message.Name));
        await _showcase.OpenAsync();
        Assert.False(_showcase.MakeVideoCommand.CanExecute(null));
        await _showcase.DraftStepsCommand.ExecuteAsync(null);
        Assert.Equal(["Order view.", "Press Save."], _showcase.Steps.Select(step => step.Narration));
        Assert.Equal(["Save", "data"], _showcase.Targets);
        _showcase.Summary = "Takes an **order**.";
        _showcase.Voice = "No voice";
        _preview.StepProblem = "Save: It is disabled.";

        await _showcase.MakeVideoCommand.ExecuteAsync(null);

        var files = Files("OrderView");
        var script = await UsageScript.LoadAsync(files.Script);
        Assert.Equal(("Order view", "Shop/OrderView.xaml", null, "Takes an **order**.", "", 2), (script!.Title, script.View, script.Sample, script.Summary, script.Voice, script.Steps.Count));
        Assert.Contains("Takes an **order**.", await File.ReadAllTextAsync(files.Page), StringComparison.Ordinal);
        Assert.True(File.Exists(files.Video));
        Assert.True(File.Exists(files.Picture));
        Assert.True(File.Exists(files.Captions));
        Assert.Equal([null, "Save: It is disabled."], _showcase.Steps.Select(step => step.Problem));
        Assert.StartsWith("The video is made, but 1 of its steps could not be done.", _showcase.Status, StringComparison.Ordinal);
        Assert.True(_showcase.ShowsVideo);
        Assert.True(File.Exists(_showcase.PlayedVideo));
        Assert.False(_showcase.IsWorking);
        Assert.Equal(["OrderView"], published);
        // Drawn anew, so that what the user did before is not in the video.
        Assert.Equal(2, _preview.Requests.Count);
    }

    [Fact]
    public async Task ACancelledVideoLeavesNoVideo()
    {
        await _showcase.OpenAsync();
        _showcase.AddStepCommand.Execute(null);
        _preview.KeepsRecording = true;
        var making = _showcase.MakeVideoCommand.ExecuteAsync(null);
        await UntilAsync(() => _preview.Recording is not null);
        Assert.True(_showcase.IsMakingVideo);
        Assert.False(_showcase.ToggleRecordingCommand.CanExecute(null));
        _showcase.MakeVideoCancelCommand.Execute(null);
        await making;
        Assert.Equal("The video was not made", _showcase.Status);
        Assert.Equal([false], _preview.Stops);
        Assert.False(File.Exists(Files("OrderView").Video));
        Assert.False(File.Exists(Files("OrderView").Script));
        Assert.False(_showcase.IsWorking);
    }

    [Fact]
    public async Task WhatTheUserDoesInARecordingBecomesTheSteps()
    {
        _preview.Live = true;
        await _showcase.OpenAsync();
        Assert.True(_showcase.IsLive);
        Assert.False(_showcase.UseRecordedStepsCommand.CanExecute(null));
        _preview.KeepsRecording = true;
        var recording = _showcase.ToggleRecordingCommand.ExecuteAsync(null);
        await UntilAsync(() => _preview.Recording is not null);
        Assert.True(_preview.Recording!.Live);
        Assert.StartsWith("Stop ", _showcase.RecordingLabel, StringComparison.Ordinal);
        await _showcase.ToggleRecordingCommand.ExecuteAsync(null);
        await recording;

        Assert.Equal([true], _preview.Stops);
        Assert.True(File.Exists(Files("OrderView").Recording));
        Assert.True(_showcase.ShowsVideo);
        Assert.Equal("Record", _showcase.RecordingLabel);
        _showcase.UseRecordedStepsCommand.Execute(null);
        var step = Assert.Single(_showcase.Steps);
        Assert.Equal(new PreviewDemoStep("", PreviewDemoAction.Click, "Save"), step.ToStep());
    }

    [Fact]
    public async Task AScriptAnAgentWroteIsShown()
    {
        await _showcase.OpenAsync();
        var files = Files("OrderView");
        await new UsageScript("Placing an order", [new("Press Save.", PreviewDemoAction.Click, "Save")], Voice: "Zira", Captions: false, Dark: true,
            Properties: [new("Total", "What the order costs.")], Width: 640, Height: 480).SaveAsync(files.Script);
        await File.WriteAllTextAsync(files.Video, "video");
        _messenger.Send(new UsagePublishedMessage(this, Path.Combine(_root, "elsewhere"), "OrderView"));
        Assert.Empty(_showcase.Steps);
        _messenger.Send(new UsagePublishedMessage(this, files.Directory, "OrderView"));
        await UntilAsync(() => _showcase.ShowsVideo);
        Assert.Equal(("Placing an order", "Zira", false, true), (_showcase.Title, _showcase.Voice, _showcase.Captions, _showcase.Dark));
        Assert.Equal("Press Save.", Assert.Single(_showcase.Steps).Narration);
        Assert.Equal((640d, 480d), (_preview.Requests[^1].Width, _preview.Requests[^1].Height));

        // What the window does not show is not lost by making the video again.
        await _showcase.AskAgentCommand.ExecuteAsync(null);
        Assert.Equal((ViewPath, null), _host.Asked);
        var kept = (await UsageScript.LoadAsync(files.Script))!;
        Assert.Equal(("What the order costs.", 640d, 480d), (Assert.Single(kept.Properties!).Description, kept.Width, kept.Height));
    }

    private async Task ChooseAsync(int subject)
    {
        int requests = _preview.Requests.Count;
        _showcase.Subject = _showcase.Subjects[subject];
        await UntilAsync(() => _preview.Requests.Count > requests && !_showcase.IsBusy);
    }

    [Fact]
    public async Task StepsNoVideoWasMadeOfAreThereAgainNextTime()
    {
        await _showcase.OpenAsync();
        // Nothing was written, so nothing is kept.
        await ChooseAsync(1);
        Assert.Empty(_host.Drafts);
        _showcase.AddStepCommand.Execute(null);
        _showcase.Steps[0].Narration = "Three stars.";
        await ChooseAsync(0);
        Assert.Empty(_showcase.Steps);
        Assert.Null(_showcase.DraftNotice);
        Assert.Equal([Files("Rating").Directory], _host.Drafts.Keys);

        await ChooseAsync(1);
        Assert.Equal("Three stars.", Assert.Single(_showcase.Steps).Narration);
        Assert.Contains("your changes from last time", _showcase.DraftNotice, StringComparison.Ordinal);
        _showcase.Steps[0].Narration = "Four stars.";
        await _showcase.DisposeAsync();

        await using var next = Create();
        await next.OpenAsync();
        next.Subject = next.Subjects[1];
        await UntilAsync(() => next.HasSteps && !next.IsBusy);
        Assert.Equal("Four stars.", Assert.Single(next.Steps).Narration);
        await next.MakeVideoCommand.ExecuteAsync(null);
        Assert.Null(next.DraftNotice);
        await UntilAsync(() => _host.Drafts.Count == 0);
        Assert.Equal("Shop.Controls.Rating", (await UsageScript.LoadAsync(Files("Rating").Script))!.Control);
    }

    [Fact]
    public async Task AnAgentsVideoLeavesStepsThatAreBeingWrittenAlone()
    {
        await _showcase.OpenAsync();
        _showcase.AddStepCommand.Execute(null);
        _showcase.Steps[0].Narration = "Mine.";
        var files = Files("OrderView");
        await new UsageScript("The agent's", [new("Theirs.")]).SaveAsync(files.Script);
        await File.WriteAllTextAsync(files.Video, "video");
        _messenger.Send(new UsagePublishedMessage(this, files.Directory, "OrderView"));
        Assert.True(_showcase.ShowsVideo);
        Assert.Equal("Mine.", Assert.Single(_showcase.Steps).Narration);
        Assert.Contains("still yours", _showcase.DraftNotice, StringComparison.Ordinal);

        await _showcase.DiscardEditsCommand.ExecuteAsync(null);
        Assert.Equal(("The agent's", "Theirs."), (_showcase.Title, Assert.Single(_showcase.Steps).Narration));
        Assert.Null(_showcase.DraftNotice);
        Assert.Empty(_host.Drafts);
    }

    [Fact]
    public async Task AScriptThatCannotBeReadIsNotWrittenOver()
    {
        var files = Files("OrderView");
        Directory.CreateDirectory(files.Directory);
        await File.WriteAllTextAsync(files.Script, """{ "title": "Mine", "steps": [ }""");
        await _showcase.OpenAsync();
        Assert.Contains("usage.json", _showcase.ScriptProblem, StringComparison.Ordinal);
        await _showcase.DraftStepsCommand.ExecuteAsync(null);
        Assert.True(_showcase.HasSteps);
        Assert.False(_showcase.MakeVideoCommand.CanExecute(null));
        await _showcase.AskAgentCommand.ExecuteAsync(null);
        Assert.Contains("\"Mine\"", await File.ReadAllTextAsync(files.Script), StringComparison.Ordinal);

        // Once it is corrected, what was written meanwhile is still there, as changes to it.
        await new UsageScript("Mine", [new("One.")]).SaveAsync(files.Script);
        await _showcase.RefreshCommand.ExecuteAsync(null);
        Assert.Null(_showcase.ScriptProblem);
        Assert.Equal(2, _showcase.Steps.Count);
        Assert.NotNull(_showcase.DraftNotice);
        Assert.True(_showcase.MakeVideoCommand.CanExecute(null));
    }

    [Fact]
    public async Task MarkupChangedWhileItsVideoIsMadeIsNotTakenForSaved()
    {
        await _showcase.OpenAsync();
        await ChooseAsync(1);
        _showcase.AddStepCommand.Execute(null);
        _preview.KeepsRecording = true;
        var making = _showcase.MakeVideoCommand.ExecuteAsync(null);
        await UntilAsync(() => _preview.Recording is not null);
        _showcase.Sample = "<c:Rating Value='5' />";
        await _preview.StopDemoAsync(keep: true, default);
        await making;
        Assert.Equal("<c:Rating />", (await UsageScript.LoadAsync(Files("Rating").Script))!.Sample);
        Assert.Equal("<c:Rating Value='5' />", Assert.Single(_host.Drafts).Value.Sample);
    }

    [Fact]
    public async Task AnotherSolutionOpenedMeanwhileGetsNoneOfItsFiles()
    {
        await _showcase.OpenAsync();
        _host.Root = Path.Combine(_root, "elsewhere");
        await _showcase.DraftStepsCommand.ExecuteAsync(null);
        await _showcase.MakeVideoCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Files("OrderView").Script));
        Assert.False(Directory.Exists(_host.Root));
    }

    [Fact]
    public async Task AScriptThatArrivesLateIsNotShownForTheNextSubject()
    {
        await new UsageScript("Stars", [new("A rating.")], "Shop/OrderView.xaml", Control: "Shop.Controls.Rating").SaveAsync(Files("Rating").Script);
        await _showcase.OpenAsync();
        var late = new TaskCompletionSource();
        _host.Reading = late.Task;
        _showcase.Subject = _showcase.Subjects[1];
        _host.Reading = Task.CompletedTask;
        await ChooseAsync(0);
        late.SetResult();
        await Task.Delay(50);
        Assert.Equal("Order view", _showcase.Title);
        Assert.Empty(_showcase.Steps);
    }

    [Fact]
    public async Task TheViewIsNotDrawnAnewWhileItIsRecorded()
    {
        await _showcase.OpenAsync();
        _showcase.AddStepCommand.Execute(null);
        _preview.KeepsRecording = true;
        var making = _showcase.MakeVideoCommand.ExecuteAsync(null);
        await UntilAsync(() => _preview.Recording is not null);
        int requests = _preview.Requests.Count;
        Assert.False(_showcase.RefreshCommand.CanExecute(null));
        ((ISampleDataHost)_showcase).SampleDataChanged();
        Assert.Equal(requests, _preview.Requests.Count);
        _showcase.MakeVideoCancelCommand.Execute(null);
        await making;
        Assert.True(_showcase.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public void StepsAreMovedAddedAndNumbered()
    {
        foreach (string text in (string[])["one", "two"])
        {
            _showcase.AddStepCommand.Execute(null);
            _showcase.Steps[^1].Narration = text;
        }
        _showcase.AddStepCommand.Execute(_showcase.Steps[0]);
        _showcase.Steps[1].Narration = "between";
        _showcase.MoveStepUpCommand.Execute(_showcase.Steps[0]);
        _showcase.MoveStepDownCommand.Execute(_showcase.Steps[0]);
        Assert.Equal(["1 between", "2 one", "3 two"], _showcase.Steps.Select(step => $"{step.Number} {step.Narration}"));
        _showcase.RemoveStepCommand.Execute(_showcase.Steps[0]);
        Assert.Equal(["1 one", "2 two"], _showcase.Steps.Select(step => $"{step.Number} {step.Narration}"));
    }

    [Fact]
    public void AStepKeepsOnlyWhatItsActionUses()
    {
        var step = new UsageStepViewModel(new("Set it.", PreviewDemoAction.Set, "Amount", "Value", "3", 1.5));
        Assert.Equal(new("Set it.", PreviewDemoAction.Set, "Amount", "Value", "3", 1.5), step.ToStep());
        step.Action = UsageStepViewModel.Actions.Single(choice => choice.Action == PreviewDemoAction.Click);
        Assert.Equal(new("Set it.", PreviewDemoAction.Click, "Amount", Hold: 1.5), step.ToStep());
        Assert.False(step.NeedsValue);
        Assert.Equal(Enum.GetValues<PreviewDemoAction>().Order(), UsageStepViewModel.Actions.Select(choice => choice.Action).Order());
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition was not met in time.");
            await Task.Delay(10);
        }
    }

    private sealed class Host(string root) : IShowcaseHost
    {
        public const string View = "<UserControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" />";
        public (string, string?)? Asked { get; private set; }

        public ViewSnapshotSource ShowcaseSource(string viewPath) => new(viewPath, View, new(ProjectDirectory(viewPath)), new(SnapshotSettings.DefaultScenario, 800, 600, SizeToRoot: true), null);
        public IReadOnlyList<ShowcaseSubject> ShowcaseControls(string viewPath) => [new("Rating", "Stars", UsageMarkup.For("Rating"), "Shop.Controls")];
        public string Root { get; set; } = root;
        public Dictionary<string, UsageScript> Drafts { get; } = [];
        /// <summary>What reading a draft waits for.</summary>
        public Task Reading { get; set; } = Task.CompletedTask;
        public string DocumentationRoot(string viewPath) => Root;
        public string ProjectDirectory(string viewPath) => Path.GetDirectoryName(viewPath)!;

        public async Task<UsageScript?> ReadUsageDraftAsync(string folder, CancellationToken cancellationToken)
        {
            await Reading;
            return Drafts.GetValueOrDefault(folder);
        }

        public Task KeepUsageDraftAsync(string folder, UsageScript? draft)
        {
            if (draft is null) Drafts.Remove(folder);
            else Drafts[folder] = draft;
            return Task.CompletedTask;
        }

        public Task AskAgentForSampleDataAsync(string viewPath) => Task.CompletedTask;
        public Task<string?> PickPictureFileAsync(string suggestedName) => Task.FromResult<string?>(null);
        public bool CopyPicture(byte[] png) => true;
        public void OpenFile(string path) { }
        public void Reveal(string path) { }
        public CancellationToken Lifetime => CancellationToken.None;

        public Task AskAgentForUsageAsync(string viewPath, string? controlType)
        {
            Asked = (viewPath, controlType);
            return Task.CompletedTask;
        }
    }

    private sealed class Narrator : INarrator
    {
        public IReadOnlyList<NarratorVoice> Voices => [new("Zira", "en-US")];
        public void Speak(string text, string? voice, string path) => throw new InvalidOperationException("No voice in tests.");
    }

    private sealed class Session(PreviewSurfaceIdentity surface) : IPreviewInteractionSession
    {
        public PreviewSurfaceIdentity Surface => surface;
        public bool IsAvailable => true;
        public bool IsAttached => false;
        public event EventHandler<PreviewInteractionEvent>? Changed { add { } remove { } }
        public Task<PreviewSurfaceResponse> UpdateAsync(PreviewSurfaceRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeactivateAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Abort(string reason) { }
    }

    /// <summary>A preview whose recordings are done at once, unless they are to go on until they are stopped.</summary>
    private sealed class Preview : IPreviewClient
    {
        private PreviewDemoStatus _status = new(PreviewDemoStage.None);
        public List<PreviewRequest> Requests { get; } = [];
        public List<bool> Stops { get; } = [];
        public PreviewDemoRequest? Recording { get; private set; }
        public string? Failure { get; set; }
        public string? StepProblem { get; set; }
        public bool KeepsRecording { get; set; }
        public bool Live { get; set; }

        public Task<PreviewSnapshot> RenderAsync(PreviewRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (Failure is not null) return Task.FromResult(new PreviewSnapshot(request.Version, false, [], 0, 0, [], [new(Failure)]));
            // A surface is only there when the view is live.
            return Task.FromResult(new PreviewSnapshot(request.Version, true, [1, 2, 3], 400, 200, [], []) { Surface = Live ? new("session", request.Version, "surface") : null });
        }

        public IPreviewInteractionSession? CreateInteractionSession(PreviewSurfaceIdentity surface) => new Session(surface);

        public Task<PreviewDemoDescription> DescribeDemoAsync(PreviewCaptureRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new PreviewDemoDescription(request.Version, true, "Shop.OrderView", [new("Save", "Button", [PreviewDemoAction.Click], new(0, 0, 10, 10), "Save")], []));

        public Task<PreviewDemoStatus> StartDemoAsync(PreviewDemoRequest request, CancellationToken cancellationToken)
        {
            Recording = request;
            _status = KeepsRecording ? new(PreviewDemoStage.Recording) : Finish();
            return Task.FromResult(_status);
        }

        private PreviewDemoStatus Finish()
        {
            File.WriteAllText(Recording!.VideoPath, "video");
            return new(PreviewDemoStage.Completed, Recording.Steps.Count, Recording.Steps.Count, 4, Recording.VideoPath,
                [.. Recording.Steps.Select((_, index) => new PreviewDemoStepResult(index, index + 1, null, index == 1 ? StepProblem : null))],
                Recording.Live ? [new("", PreviewDemoAction.Click, "Save")] : null);
        }

        public Task<PreviewDemoStatus> GetDemoAsync(CancellationToken cancellationToken) => Task.FromResult(_status);

        public Task<PreviewDemoStatus> StopDemoAsync(bool keep, CancellationToken cancellationToken)
        {
            Stops.Add(keep);
            _status = keep ? Finish() : new(PreviewDemoStage.Cancelled);
            return Task.FromResult(_status);
        }

        public event EventHandler<string>? Disconnected { add { } remove { } }
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<PreviewHostSession> GetSessionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewSurfaceResponse> UpdateSurfaceAsync(PreviewSurfaceRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewSurfaceHeartbeat> HeartbeatSurfaceAsync(PreviewSurfaceHeartbeatRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewSnapshot> CaptureAsync(PreviewCaptureRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewInspection> InspectAsync(PreviewNodeRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewInspection> PickAsync(PreviewPickRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewEditResult> SetPropertyAsync(PreviewPropertyEdit request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewPropertyValidation> ValidatePropertyAsync(PreviewPropertyEdit request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewLayoutValidationResult> ValidateLayoutEditAsync(PreviewLayoutValidationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<AppearanceResponse> GetAppearanceAsync(AppearanceRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BindingSourceResponse> GetBindingSourceAsync(BindingSourceRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

/// <summary>Showcases in the real shell: one for each view, until its window closes.</summary>
public sealed class ShowcaseShellTests
{
    [Fact]
    public async Task AViewHasOneShowcaseUntilItsWindowIsClosed()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        shell.ShowcaseClients = () => new PreviewVariantsViewModelTests.FakeVariantPreview();
        var shown = new List<ShowcaseViewModel>();
        shell.ShowcaseRequested += shown.Add;
        await shell.OpenShowcaseCommand.ExecuteAsync(null);
        Assert.Empty(shown);
        Assert.StartsWith("Open a XAML view", shell.Status, StringComparison.Ordinal);

        string view = await test.CreateFileAsync("MainView.xaml", """<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" />""");
        await shell.OpenDocumentAsync(view);
        // The designer shows nothing: the view comes from the editor.
        Assert.Null(shell.Designer.SourcePath);
        await shell.OpenShowcaseCommand.ExecuteAsync(null);
        Assert.NotNull(shown[0].Picture);
        await shell.OpenShowcaseCommand.ExecuteAsync(null);
        Assert.Equal(2, shown.Count);
        Assert.Same(shown[0], shown[1]);
        Assert.Equal((view, "MainView showcase — WpfStudio"), (shown[0].ViewPath, shown[0].WindowTitle));
        Assert.Null(shown[0].Problem);

        shell.CloseShowcase(shown[0]);
        await shell.OpenShowcaseCommand.ExecuteAsync(null);
        Assert.NotSame(shown[0], shown[2]);
        shell.CloseShowcase(shown[2]);
    }
}
