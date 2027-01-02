using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Documents;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Shell.Tests;

/// <summary>A XAML tab split with its live preview: the split chip, Shift+F7, what is remembered and which split the designer serves.</summary>
public sealed class SplitDesignerTests
{
    private const string View = "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\n  <TextBlock Text=\"Hello\" />\n</Grid>\n";

    [Fact]
    public Task TogglingTheSplitKeepsTheDocumentItsCaretAndUnsavedText() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var editor = (await OpenViewsAsync(test, "MainWindow.xaml"))[0];
        var split = Assert.IsType<XamlSplitViewModel>(editor.Split);
        Assert.True(split.CanSplit);
        Assert.False(split.IsSplit);
        editor.State.Content = View.Replace("Hello", "Hello, split", StringComparison.Ordinal);
        editor.State.CaretOffset = 42;
        test.Shell.ActiveDocument = editor;

        test.Shell.ToggleSplitCommand.Execute(null);
        Assert.True(split.ShowsSplit);
        var view = new object();
        split.SetShown(view, true);
        await UntilAsync(() => split.HasLiveDesigner, "the split previews its file");

        test.Shell.ToggleSplitCommand.Execute(null);
        Assert.False(split.IsSplit);
        Assert.False(split.IsLive);
        Assert.Null(split.LiveDesigner);
        Assert.Same(editor, test.Shell.ActiveDocument);
        Assert.Same(split, editor.Split);
        Assert.Contains(editor, test.Shell.Documents);
        Assert.Equal(42, editor.State.CaretOffset);
        Assert.Contains("Hello, split", editor.State.Content, StringComparison.Ordinal);
        Assert.True(editor.State.IsDirty);
    }, Preview());

    [Fact]
    public Task TheSplitAndItsLayoutAreSavedForTheWorkspaceAndRestoredWithTheTab() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var editors = await OpenViewsAsync(test, "MainWindow.xaml", "OrdersView.xaml");
        var split = editors[0].Split!;
        split.IsSplit = true;
        split.StackedCommand.Execute(null);
        split.SwapCommand.Execute(null);
        split.SetRatio(0.3);
        await test.Shell.SplitViews.PendingSave;

        var saved = new SplitViewBook();
        saved.Load(await new WorkspaceStateStore<SplitDocumentState>("split-views", Path.Combine(test.Root, "state")).LoadAsync(test.Shell.Workspace!.Path));
        var expected = new SplitLayout(SplitOrientation.Stacked, 0.3, PreviewFirst: true);
        Assert.Equal(new SplitDocumentState(editors[0].State.Path, true, expected), saved.StateFor(editors[0].State.Path, splitEveryFile: false));
        // The other file was never split; it takes the last layout chosen when it is.
        Assert.False(saved.IsSplit(editors[1].State.Path, splitEveryFile: false));
        editors[1].Split!.IsSplit = true;
        Assert.Equal(expected, editors[1].Split!.Layout);
        editors[1].Split!.IsSplit = false;

        Assert.True(await test.Shell.CloseDocumentAsync(editors[0], discardChanges: true));
        Assert.DoesNotContain(split, test.Shell.SplitViews.Splits);
        await test.Shell.OpenDocumentAsync(editors[0].State.Path);
        var reopened = test.Shell.Documents.Single(document => document.State.Path == editors[0].State.Path).Split!;
        Assert.NotSame(split, reopened);
        Assert.True(reopened.IsSplit);
        Assert.Equal(expected, reopened.Layout);
    }, Preview());

    [Fact]
    public Task SplitEveryXamlFileOpensNewFilesSplitInTheLastLayoutButKeepsAFileTurnedOff() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var editors = await OpenViewsAsync(test, "MainWindow.xaml", "OrdersView.xaml", "CustomersView.xaml");
        editors[0].Split!.IsSplit = true;
        editors[0].Split!.StackedCommand.Execute(null);
        editors[1].Split!.IsSplit = true;
        editors[1].Split!.IsSplit = false;
        test.Shell.Editor.SplitEveryXamlFile = true;
        Assert.True(test.Shell.Editor.ToSettings().SplitEveryXamlFile);
        foreach (var editor in editors[1..]) Assert.True(await test.Shell.CloseDocumentAsync(editor, discardChanges: true));
        await test.Shell.OpenDocumentAsync(editors[1].State.Path);
        await test.Shell.OpenDocumentAsync(editors[2].State.Path);
        var turnedOff = test.Shell.Documents.Single(document => document.State.Path == editors[1].State.Path).Split!;
        var fresh = test.Shell.Documents.Single(document => document.State.Path == editors[2].State.Path).Split!;
        Assert.False(turnedOff.IsSplit);
        Assert.True(fresh.IsSplit);
        Assert.Equal(SplitOrientation.Stacked, fresh.Layout.Orientation);
    }, Preview());

    [Fact]
    public Task OnlyTheActiveSplitOnScreenHoldsThePreviewAndItsInteraction()
    {
        var client = new SplitPreview();
        return ShellTestContext.OnUiThreadAsync(async test =>
        {
            var editors = await OpenViewsAsync(test, "MainWindow.xaml", "OrdersView.xaml");
            var (first, second) = (editors[0].Split!, editors[1].Split!);
            first.IsSplit = second.IsSplit = true;
            // Two document panes side by side: both splits are on screen.
            object firstView = new(), secondView = new();
            first.SetShown(firstView, true); second.SetShown(secondView, true);

            test.Shell.ActiveDocument = editors[0];
            await UntilAsync(() => first.HasLiveDesigner && test.Shell.Designer.IsCurrent, "the active split previews its file");
            Assert.Same(first, test.Shell.SplitViews.Live);
            Assert.False(second.IsLive);
            Assert.Null(second.LiveDesigner);
            Assert.Equal(editors[0].State.Path, test.Shell.Designer.SourcePath);

            test.Shell.Designer.EnterSplitInteractionCommand.Execute(null);
            Assert.True(test.Shell.Designer.IsInteractingInSplit);
            Assert.False(test.Shell.Designer.IsInteractingInDesigner);

            test.Shell.ActiveDocument = editors[1];
            Assert.Same(second, test.Shell.SplitViews.Live);
            Assert.False(first.IsLive);
            Assert.Null(first.LiveDesigner);
            Assert.False(test.Shell.Designer.IsInteracting);
            Assert.False(test.Shell.Designer.InteractsInSplit);
            await UntilAsync(() => second.HasLiveDesigner, "the newly active split previews its file");
            Assert.True(client.Sessions.Single().Deactivations > 0);

            // A tab that is not on screen, or whose preview is folded away, holds nothing.
            second.CollapsePreviewCommand.Execute(null);
            Assert.Same(first, test.Shell.SplitViews.Live);
            first.SetShown(firstView, false);
            Assert.Null(test.Shell.SplitViews.Live);
            Assert.False(first.IsLive || second.IsLive);
        }, services => services.AddSingleton<IPreviewClient>(client));
    }

    [Fact]
    public Task FilesChangingOnDiskLeaveAPreviewOpenAndAnotherProjectOpensItAgain()
    {
        var client = new SplitPreview();
        return ShellTestContext.OnUiThreadAsync(async test =>
        {
            var editor = (await OpenViewsAsync(test, "MainWindow.xaml"))[0];
            var split = editor.Split!;
            test.Shell.ActiveDocument = editor;
            split.IsSplit = true;
            split.SetShown(new object(), true);
            await UntilAsync(() => split.HasLiveDesigner && test.Shell.Designer.IsCurrent, "the split previews its file");
            int renders = client.Renders;
            long revision = editor.XamlContextRevision;

            // As a saved C# file does: its types are unknown for a moment, and the project is the same all along.
            for (int batch = 0; batch < 3; batch++)
            {
                editor.SetXamlContextUnavailable("Checking changed project source files…");
                editor.SetXamlProjects([.. editor.XamlProjects]);
            }
            editor.SetXamlContextUnavailable(null);

            // Opening the preview again waits its turn on this thread. After that turn it is under way, which leaves the preview out of
            // date, or done and counted.
            await test.Services.GetRequiredService<IUiDispatcher>().InvokeAsync(() => { });

            Assert.True(test.Shell.Designer.IsCurrent);
            Assert.Equal(revision + 2, editor.XamlContextRevision);
            Assert.Equal(renders, client.Renders);
            Assert.True(split.HasLiveDesigner);

            editor.SetXamlProjects([.. editor.XamlProjects.Select(project => project with { OutputPath = Path.Combine(test.Root, "elsewhere") })]);
            await UntilAsync(() => client.Renders > renders && split.HasLiveDesigner, "the split previews its file with the project as it is now");
        }, services =>
        {
            services.AddSingleton<IPreviewClient>(client);
            // The test tells of the changed files itself. News of the files it has just written would count as well.
            services.AddSingleton<KnownSourceWatcherFactory>((_, _, _, _, _) => new SilentWatcher());
        });
    }

    [Fact]
    public Task TheDesignerPaneTakingAnotherFileReleasesTheSplit() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var editors = await OpenViewsAsync(test, "MainWindow.xaml", "OrdersView.xaml");
        var split = editors[0].Split!;
        split.IsSplit = true;
        split.SetShown(new object(), true);
        test.Shell.ActiveDocument = editors[0];
        await UntilAsync(() => split.HasLiveDesigner, "the split previews its file");

        test.Shell.ActiveDocument = editors[1];
        await test.Shell.OpenDesignerCommand.ExecuteAsync(null);
        Assert.Equal(editors[1].State.Path, test.Shell.Designer.SourcePath);
        Assert.False(split.IsLive);
        Assert.True(split.CanShowPreviewHere);

        split.ShowPreviewHereCommand.Execute(null);
        await UntilAsync(() => split.HasLiveDesigner, "the split takes the preview back when asked");
    }, Preview());

    [Fact]
    public Task AHiddenSplitStopsRenderingEditsButThePanesOwnPreviewGoesOn()
    {
        var client = new SplitPreview();
        return ShellTestContext.OnUiThreadAsync(async test =>
        {
            var editor = (await OpenViewsAsync(test, "MainWindow.xaml"))[0];
            var split = editor.Split!;
            split.IsSplit = true;
            var view = new object();
            split.SetShown(view, true);
            test.Shell.ActiveDocument = editor;
            await UntilAsync(() => split.HasLiveDesigner && test.Shell.Designer.IsCurrent, "the split previews its file");

            // Folded away, then behind another tab, the split's preview lets go of the file: edits render nothing.
            split.CollapsePreviewCommand.Execute(null);
            Assert.Null(test.Shell.SplitViews.Live);
            Assert.Null(test.Shell.Designer.SourcePath);
            var renders = client.Renders;
            editor.State.Content = View.Replace("Hello", "Hello, folded", StringComparison.Ordinal);
            await Task.Delay(800);
            Assert.Equal(renders, client.Renders);

            split.ShowBothCommand.Execute(null);
            await UntilAsync(() => split.HasLiveDesigner && test.Shell.Designer.IsCurrent, "the unfolded split previews its file again");
            Assert.True(client.Renders > renders);
            split.SetShown(view, false);
            Assert.Null(test.Shell.Designer.SourcePath);
            renders = client.Renders;
            editor.State.Content = View.Replace("Hello", "Hello, hidden", StringComparison.Ordinal);
            await Task.Delay(800);
            Assert.Equal(renders, client.Renders);

            // A preview the designer pane opened stays when the split is hidden, and goes on following edits.
            split.SetShown(view, true);
            await UntilAsync(() => split.HasLiveDesigner && test.Shell.Designer.IsCurrent, "the split previews its file once shown");
            await test.Shell.OpenDesignerCommand.ExecuteAsync(null);
            Assert.Equal(editor.State.Path, test.Shell.Designer.SourcePath);
            split.SetShown(view, false);
            Assert.Null(test.Shell.SplitViews.Live);
            Assert.Equal(editor.State.Path, test.Shell.Designer.SourcePath);
            renders = client.Renders;
            editor.State.Content = View.Replace("Hello", "Hello, pane", StringComparison.Ordinal);
            await UntilAsync(() => client.Renders > renders, "the pane's preview renders the edit");
        }, services => services.AddSingleton<IPreviewClient>(client));
    }

    [Fact]
    public Task ANonXamlTabHasNoSplitAndALooseXamlFileCannotSplit() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        await OpenViewsAsync(test, "MainWindow.xaml");
        var code = await test.CreateFileAsync("MainViewModel.cs", "class MainViewModel { }\n");
        await test.Shell.OpenDocumentAsync(code);
        var csharp = test.Shell.Documents.Single(document => document.State.Path == code);
        Assert.Null(csharp.Split);
        test.Shell.ActiveDocument = csharp;
        test.Shell.ToggleSplitCommand.Execute(null);
        Assert.StartsWith("Split works on XAML files", test.Shell.Status, StringComparison.Ordinal);
        Assert.DoesNotContain(test.Shell.SplitViews.Splits, split => split.Editor == csharp);

        // XAML that belongs to no project of the workspace has no preview context to show beside it.
        var loose = await test.CreateFileAsync(Path.Combine("Loose", "Sketch.xaml"), View);
        await test.Shell.OpenDocumentAsync(loose);
        var sketch = test.Shell.Documents.Single(document => document.State.Path == loose);
        Assert.False(sketch.Split!.CanSplit);
        test.Shell.ActiveDocument = sketch;
        test.Shell.ToggleSplitCommand.Execute(null);
        Assert.False(sketch.Split.IsSplit);
        Assert.Contains("project of the open workspace", test.Shell.Status, StringComparison.Ordinal);
    }, Preview());

    private static Action<IServiceCollection> Preview() { var client = new SplitPreview(); return services => services.AddSingleton<IPreviewClient>(client); }

    private static async Task<EditorViewModel[]> OpenViewsAsync(ShellTestContext test, params string[] names)
    {
        var paths = new List<string>();
        foreach (var name in names) paths.Add(await test.CreateFileAsync(Path.Combine("Views", name), View));
        var project = new WorkspaceProject("demo", "Demo", Path.Combine(test.Root, "Demo.csproj"), "net10.0-windows", null, true,
            [.. paths.Select(path => new WorkspaceFile(path, Path.GetFileName(path), "Page"))]);
        test.Shell.Workspace = new(Path.Combine(test.Root, "Demo.sln"), "10.0", [project], []);
        await test.Shell.SplitViews.PendingLoad;
        var editors = new List<EditorViewModel>();
        foreach (var path in paths)
        {
            await test.Shell.OpenDocumentAsync(path);
            editors.Add(test.Shell.Documents.Single(document => document.State.Path == path));
        }
        return [.. editors];
    }

    private sealed class SplitPreview : IPreviewClient
    {
        public List<SplitInteraction> Sessions { get; } = [];
        public int Renders { get; private set; }
        public event EventHandler<string>? Disconnected { add { } remove { } }
        public IPreviewInteractionSession? CreateInteractionSession(PreviewSurfaceIdentity surface)
        {
            var session = new SplitInteraction(surface);
            Sessions.Add(session);
            return session;
        }
        private static PreviewNode Node() => new("1", null, null, "System.Windows.Controls.TextBlock", "Greeting", new(0, 0, 100, 30), null, true);
        public Task<PreviewSnapshot> RenderAsync(PreviewRequest request, CancellationToken cancellationToken)
        {
            Renders++;
            return Task.FromResult(new PreviewSnapshot(request.Version, true, [1], 100, 30, [Node()], [], Surface: new("split-session", request.Version, "surface-" + request.Version)));
        }
        public Task<PreviewInspection> InspectAsync(PreviewNodeRequest request, CancellationToken cancellationToken) => Task.FromResult(new PreviewInspection(request.Version, Node(), [], []));
        public Task<PreviewInspection> PickAsync(PreviewPickRequest request, CancellationToken cancellationToken) => Task.FromResult(new PreviewInspection(request.Version, Node(), [], []));
        public Task<PreviewEditResult> SetPropertyAsync(PreviewPropertyEdit request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PreviewPropertyValidation> ValidatePropertyAsync(PreviewPropertyEdit request, CancellationToken cancellationToken) => Task.FromResult(new PreviewPropertyValidation(false));
        public Task<AppearanceResponse> GetAppearanceAsync(AppearanceRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AppearanceResponse(request, AppearanceSnapshot.Unavailable("Not in this test.")));
        public Task<BindingSourceResponse> GetBindingSourceAsync(BindingSourceRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new BindingSourceResponse(request, false, Status: "Not in this test."));
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SplitInteraction(PreviewSurfaceIdentity surface) : IPreviewInteractionSession
    {
        public PreviewSurfaceIdentity Surface { get; } = surface;
        public bool IsAvailable => true;
        public bool IsAttached => false;
        public int Deactivations { get; private set; }
        public event EventHandler<PreviewInteractionEvent>? Changed { add { } remove { } }
        public Task<PreviewSurfaceResponse> UpdateAsync(PreviewSurfaceRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new PreviewSurfaceResponse(request, true));
        public Task DeactivateAsync(CancellationToken cancellationToken = default) { Deactivations++; return Task.CompletedTask; }
        public void Abort(string reason) { }
    }
}
