using System.Windows;
using Microsoft.Extensions.Options;
using WpfStudio.Bridge;
using WpfStudio.Bridge.Xaml;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Contributions.Settings;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Host.Studio;
using WpfStudio.Extensions.Tests.Host;
using WpfStudio.Extensions.Tests.NewModel;

namespace WpfStudio.Extensions.Tests.Studio;

/// <summary>
/// Extensions that are made for WpfStudio. The tests install the package that building the sample makes.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class StudioExtensionTests(UiThread ui)
{
    private const string Owner = "To-do comments";
    private const string Pane = "Extension:TodoExtension.TodoView";

    [Fact]
    public Task CommandsAreInTheirMenus() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var registry = host.Get<IContributionRegistry>();

        var menu = registry
            .MenuAt(MenuPlaces.Extensions)
            .OfType<SubmenuNode>()
            .Single(node => node.Menu.Owner == Owner);
        Assert.Equal(["Add a to-do comment", "Measure this view"], menu.Items.OfType<CommandNode>().Select(node => node.Command.Title));
        Assert.Contains(registry.MenuAt(MenuPlaces.EditorContext).OfType<CommandNode>(), node => node.Command.Title == "Add a to-do comment");
        Assert.Contains(registry.MenuAt(MenuPlaces.View).OfType<CommandNode>(), node => node.Command.Title == Owner);
    });

    [Fact]
    public Task CommandChangesTheOpenFile() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var command = Command(host, "Add a to-do comment");
        command.Refresh();
        Assert.False(command.IsEnabled);

        var document = await OpenAsync(host, "  class Notes { }");
        command.Refresh();
        Assert.True(command.IsEnabled);
        await command.RunAsync("write");

        Assert.Equal($"  // TODO: write{Environment.NewLine}  class Notes {{ }}", document.Text);
    });

    [Fact]
    public Task PaneShowsItsViewModel() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        await OpenAsync(host, "// TODO: first\n\n// FIXME second");
        var pane = host.Get<IContributionRegistry>().FindPane(Pane);

        var view = Assert.IsAssignableFrom<FrameworkElement>(await (pane?.Handler.CreateAsync(pane) ?? throw new InvalidOperationException("There is no pane.")));

        Assert.Equal(["first 1", "second 3"], TextsOf(view.DataContext));
        await Command(host, Owner).RunAsync();
        Assert.Contains($"pane {Pane}", host.Ide.Calls);
    });

    [Fact]
    public Task SettingsAreKeptAndTold() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        await OpenAsync(host, "// TODO: first\n// LATER: second");
        var registry = host.Get<IContributionRegistry>();
        var pane = registry.FindPane(Pane) ?? throw new InvalidOperationException("There is no pane.");
        var view = Assert.IsAssignableFrom<FrameworkElement>(await pane.Handler.CreateAsync(pane));
        var page = registry.OptionsPages.Single(page => page.Owner == Owner);

        var words = Assert.Single(Assert.Single(Assert.IsType<SettingsForm>(await page.Handler.OpenAsync()).Groups).Settings);
        Assert.Equal("Words", words.Name);
        words.Text = "LATER";
        Assert.Equal(["first 1"], TextsOf(view.DataContext));
        Assert.True(await page.Handler.ApplyAsync());

        Assert.Equal(["second 2"], TextsOf(view.DataContext));
        var file = Assert.Single(Directory.GetFiles(host.Get<IOptions<ExtensionHostOptions>>().Value.Data, "TodoExtension.TodoSettings.json", SearchOption.AllDirectories));
        Assert.Contains("LATER", await File.ReadAllTextAsync(file));
    });

    [Fact]
    public Task HelperSpeaksUntilTheExtensionStops() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var document = await OpenAsync(host, "// TODO: first\n// TODO: second");
        var helpers = host.Get<ICodeHelperTable>().After<IHoverHelper>([]);

        var texts = await Assert.Single(helpers).DescribeAsync(new CodePlace(document.Path, 20));
        Assert.Equal(new MarkdownText("To-do comment **2** of 2 in this file"), Assert.Single(texts));

        host.Get<IExtensionHost>().Stop();
        Assert.Empty(helpers);
    });

    [Fact]
    public Task MethodsBecomeToolsForAgents() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        await OpenAsync(host, "// TODO: first");

        var tool = Assert.Single(host.Features.Tools);
        Assert.Equal("list_todos", tool.Name);
        Assert.Equal("ListAsync", tool.Method.Method.Name);

        host.Get<IExtensionHost>().Stop();
        Assert.Empty(host.Features.Tools);
    });

    [Fact]
    public Task WhatOnlyWpfStudioHasCanBeUsed() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var view = host.Workspace.PathOf("App", "MainWindow.xaml");
        Directory.CreateDirectory(Path.GetDirectoryName(view) ?? "");
        await File.WriteAllTextAsync(view, "<Window />");
        await ((IIdeDocuments)host.Workspace).OpenAsync(view);

        await Command(host, "Measure this view").RunAsync();

        Assert.Equal("MainWindow.xaml is 300 × 200 pixels large.", host.Ide.Text);
        Assert.Same(host.Features, WpfStudioIde.Find<IXamlPreviews>());
        Assert.Null(WpfStudioIde.Find<IXamlDesigner>());
    });

    [Fact]
    public Task LibraryWithoutAnExtensionIsReported() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        await host.InstallAsync("Empty.vsix", file => TestPackages.WriteStudio(file, typeof(StudioExtensionTests).Assembly.Location));

        await ModelSample.WaitAsync(() => host.Troubles.Count > 0);
        Assert.Contains("no public class that implements IStudioExtension", Assert.Single(host.Troubles).Error.Message);
    });

    [Fact]
    public void NothingIsFoundOutsideWpfStudio()
    {
        WpfStudioIde.Attach([]);

        Assert.False(WpfStudioIde.IsRunning);
        Assert.Null(WpfStudioIde.Find<IXamlPreviews>());
    }

    private static async Task<RunningHost> StartAsync()
    {
        var host = await RunningHost.StartAsync();
        await host.InstallAsync("Todo.vsix", file => File.Copy(Path.Combine(AppContext.BaseDirectory, "TodoExtension.vsix"), file));
        await ModelSample.WaitAsync(() => host.Features.Tools.Count > 0 || host.Troubles.Count > 0);
        Assert.Empty(host.Troubles);

        return host;
    }

    private static async Task<IIdeDocument> OpenAsync(RunningHost host, string text)
    {
        var file = host.Workspace.PathOf("App", "Notes.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(file) ?? "");
        await File.WriteAllTextAsync(file, text);

        return await ((IIdeDocuments)host.Workspace).OpenAsync(file) ?? throw new InvalidOperationException("The file didn't open.");
    }

    private static ContributedCommand Command(RunningHost host, string title) =>
        host.Get<IContributionRegistry>().Commands.Single(command => command.Title == title);

    // The view model's type is the extension's own, which the tests don't know.
    private static IReadOnlyList<string> TextsOf(dynamic viewModel)
    {
        var texts = new List<string>();
        foreach (var todo in viewModel.Todos)
        {
            texts.Add($"{todo.Text} {todo.Line}");
        }

        return texts;
    }
}
