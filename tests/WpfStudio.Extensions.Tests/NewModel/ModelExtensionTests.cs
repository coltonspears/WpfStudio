using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Tests.Editing;
using WpfStudio.Extensions.Tests.Host;
using WpfStudio.Extensions.Tests.LanguageServers;

namespace WpfStudio.Extensions.Tests.NewModel;

/// <summary>
/// Extensions of Visual Studio's newer model.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class ModelExtensionTests(UiThread ui)
{
    [Fact]
    public Task CommandsAndMenusAreInTheWindow() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var sample = await ModelSample.StartAsync(host);
        var registry = host.Get<IContributionRegistry>();

        var menu = Assert.IsType<SubmenuNode>(Assert.Single(registry.MenuAt(MenuPlaces.Tools), node => node is SubmenuNode));
        Assert.Equal("Sample tools", menu.Menu.Title);
        Assert.Collection(
            menu.Items,
            node => Assert.Equal("Count", Assert.IsType<CommandNode>(node).Command.Title),
            node => Assert.IsType<SeparatorNode>(node),
            node => Assert.Equal("Break", Assert.IsType<CommandNode>(node).Command.Title));

        var count = sample.Command("CountCommand");
        Assert.Equal(["Ctrl+Shift+G"], count.Shortcuts);
        Assert.Equal("Counts one more", count.Detail);
        Assert.NotEqual("", count.Icon?.Glyph);

        // The one class that can't be made takes none of the others with it.
        Assert.Equal("Not today.", Assert.Single(host.Troubles).Error.GetBaseException().Message);
    });

    [Fact]
    public Task LibraryInAFolderIsFound() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        await host.InstallAsync("Model.vsix", SampleExtension.WriteModelInAFolder);

        await ModelSample.WaitAsync(() => host.Get<IContributionRegistry>().Commands.Any(command => command.Owner == "Sample Model"));
    });

    [Fact]
    public Task CommandRunsAndChangesItsTitle() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var sample = await ModelSample.StartAsync(host);
        var count = sample.Command("CountCommand");
        count.Refresh();
        Assert.False(count.IsEnabled);
        host.Workspace.SelectedPath = host.Workspace.PathOf("App", "Notes.cs");
        count.Refresh();
        Assert.True(count.IsEnabled);

        await count.RunAsync();
        await count.RunAsync();

        Assert.Equal("Counted 2", count.Title);
        Assert.Equal($"1 Notes.cs{Environment.NewLine}2 Notes.cs{Environment.NewLine}", host.Ide.Outputs["Sample"]);
        Assert.Equal("It broke.", (await Assert.ThrowsAsync<InvalidOperationException>(() => sample.Command("BrokenCommand").RunAsync())).Message);
    });

    [Fact]
    public Task QuestionsAndWindowsShow() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var sample = await ModelSample.StartAsync(host);

        await sample.Command("AskCommand").RunAsync();

        Assert.Equal(["ok True", "name Ada!", "dialog Close"], sample.Seen);
        Assert.NotNull(host.Ide.Question?.Content);
        Assert.Contains("progress Working 0.5", host.Ide.Calls);
        Assert.Contains("end Working", host.Ide.Calls);
        Assert.Contains(host.Ide.Calls, call => call.StartsWith("pane ", StringComparison.Ordinal));
    });

    [Fact]
    public Task ToolWindowShowsRemoteContent() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        _ = await ModelSample.StartAsync(host);
        var registry = host.Get<IContributionRegistry>();
        var pane = Assert.Single(registry.Panes, pane => pane.Owner == "Sample Model");
        Assert.Equal(PaneSide.Document, pane.Side);
        Assert.Equal("Sample window", pane.Title);

        var view = Assert.IsType<ContentPresenter>(await pane.Handler.CreateAsync(pane, CancellationToken.None));
        view.Measure(new System.Windows.Size(200, 200));
        view.Arrange(new System.Windows.Rect(0, 0, 200, 200));
        view.UpdateLayout();
        var panel = Assert.IsType<StackPanel>(VisualTreeHelper.GetChild(view, 0));
        var text = Assert.IsType<TextBlock>(panel.Children[0]);
        Assert.Equal("nothing yet", text.Text);

        Assert.IsType<Button>(panel.Children[1]).RaiseEvent(new System.Windows.RoutedEventArgs(ButtonBase.ClickEvent));
        panel.Children.OfType<Button>().Single().Command.Execute("care");
        await ModelSample.WaitAsync(() => text.Text == "pressed with care");

        Assert.Equal("pressed with care", Assert.Single(Assert.IsType<ItemsControl>(panel.Children[2]).Items.OfType<string>()));
        var bar = Assert.Single(host.Ide.Calls, call => call.StartsWith("toolbar ", StringComparison.Ordinal))["toolbar ".Length..];
        Assert.Equal("Count", Assert.IsType<CommandNode>(Assert.Single(registry.MenuAt(bar))).Command.Title);
    });

    [Fact]
    public Task EditorsAreReadAndChanged() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowQuietAsync("one\r\ntwo\r\nthree");
        var sample = await ModelSample.StartAsync(shown.Host);
        await shown.WaitForSessionAsync();
        await sample.WaitForAsync("opened 3");

        await sample.Command("EditCommand").RunAsync();

        Assert.Equal("// loud\r\none\r\nTWO\r\nthree", shown.Editor.Text);
        Assert.Equal("TWO", shown.Editor.SelectedText);
        await sample.WaitForAsync("edited 0 '// loud\r\n' 15 24");

        shown.Arrange();
        await ModelSample.WaitAsync(() => shown.Panel.Children.Count > 1);
        shown.View.Close();
        await sample.WaitForAsync("closed");
    });

    [Fact]
    public Task FilesAreFollowed() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var sample = await ModelSample.StartAsync(host);
        host.Workspace.Show("Notes.cs");
        host.Workspace.SelectedPath = host.Workspace.PathOf("App", "Notes.cs");

        await sample.Command("WatchCommand").RunAsync();

        await sample.WaitForAsync("close Notes.cs");
        Assert.Equal(["open Notes.cs", "save Notes.cs", "close Notes.cs"], sample.Seen);
        Assert.Empty(host.Get<IIdeDocuments>().Open);
    });

    [Fact]
    public Task LanguageServerHearsOfItsFiles() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var sample = await ModelSample.StartAsync(host);
        var server = new ScriptedServer();
        sample.Connect(() => server.Start().Input);
        host.Workspace.Show("Notes.foo");

        await host.Get<IIdeDocuments>().OpenAsync(host.Workspace.PathOf("App", "Notes.foo"));

        await sample.WaitForAsync("server Succeeded");
        await ModelSample.WaitAsync(() => server.Methods.Contains("textDocument/didOpen"));
    });
}
