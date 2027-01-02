using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Keymap;
using WpfStudio.App.Services;
using WpfStudio.Core.Keymap;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Shell.Tests;

public sealed class ExtensionContributionTests
{
    [Fact]
    public async Task AnAddedCommandIsInThePaletteAndTheKeymap()
    {
        await using var context = new ShellTestContext();
        var handler = new Handler();
        var keymap = context.Services.GetRequiredService<KeymapService>();
        keymap.SetDefaults([KeyValuePair.Create("SaveCommand", (IReadOnlyList<Shortcut>)[Shortcut.Parse("Ctrl+S")!])]);

        using var added = Registry(context).Add(new ContributionSet { Commands = [Command("Count words", handler, "Ctrl+Alt+9", "Ctrl+S")] });

        var entry = Assert.Single(context.Shell.Features.Extensions.Added.Commands.PaletteEntries());
        await entry.Execute();
        Assert.Equal(["Count words"], handler.Ran);
        Assert.Equal("Ctrl+Alt+9", entry.Shortcut);
        var id = keymap.Map.Commands.Single(id => id.Contains("Count words", StringComparison.Ordinal));
        Assert.Equal("Count words", keymap.Describe(id).Name);
        var (path, parameter) = ShortcutCatalog.Split(id);
        Assert.Equal("Features.Extensions.Added.Commands.RunCommand", path);
        Assert.Equal("test:Count words", parameter);
    }

    [Fact]
    public async Task AFailingCommandIsReportedAndDoesNotEscape()
    {
        await using var context = new ShellTestContext();
        var commands = context.Shell.Features.Extensions.Added.Commands;
        var command = Command("Break", new Handler { Error = new InvalidOperationException("no") });
        ExtensionTroubleMessage? trouble = null;
        context.Services.GetRequiredService<IMessenger>()
            .Register<ExtensionTroubleMessage>(this, (_, message) => trouble = message);

        await commands.RunItemCommand.ExecuteAsync(command);

        Assert.Equal("no", trouble?.Error.Message);
        Assert.Equal("Test", trouble?.Owner);
    }

    [Fact]
    public async Task APaneWaitsForItsExtensionAndIsFilledWhenShown()
    {
        await using var context = new ShellTestContext();
        var panes = context.Shell.Features.Extensions.Added.Panes;
        var pane = panes.For("Extension:1", "Saved title");
        pane.IsShown = true;
        Assert.False(pane.HasContent);
        Assert.Contains("isn't installed", pane.Status, StringComparison.Ordinal);

        Registry(context).Add(new ContributionSet { Panes = [new ContributedPane("Extension:1", "Results", "Test", PaneSide.Right, new PaneHandler())] });

        Assert.Equal("content", pane.Content);
        Assert.Equal("Saved title", pane.Title);
        var shown = "";
        context.Services.GetRequiredService<IMessenger>().Register<ShowToolMessage>(this, (_, message) => shown = message.ToolId);
        panes.Show("Extension:1");
        Assert.Equal("Extension:1", shown);
    }

    [Fact]
    public async Task FilledPaneTellsWhenItComesIntoViewAndGoes()
    {
        await using var context = new ShellTestContext();
        var pane = context.Shell.Features.Extensions.Added.Panes.For("Extension:1", "Saved title");
        var seen = new List<PaneShownMessage>();
        context.Services.GetRequiredService<IMessenger>().Register<List<PaneShownMessage>, PaneShownMessage>(seen, (list, message) => list.Add(message));

        pane.IsShown = true;
        pane.IsShown = false;
        pane.IsShown = true;
        Registry(context).Add(new ContributionSet { Panes = [new ContributedPane("Extension:1", "Results", "Test", PaneSide.Right, new PaneHandler())] });
        pane.IsShown = false;

        Assert.Equal([new PaneShownMessage("Extension:1", IsShown: true), new PaneShownMessage("Extension:1", IsShown: false)], seen);
    }

    [Fact]
    public async Task SettingsOfAnExtensionOpenAndSave()
    {
        await using var context = new ShellTestContext();
        var options = context.Shell.Features.Extensions.Added.Options;
        var handler = new OptionsHandler();
        Registry(context).Add(new ContributionSet { OptionsPages = [new ContributedOptionsPage("page", "Sample", "General", "Test", handler)] });

        context.Services.GetRequiredService<IMessenger>().Send(new ShowOptionsPageMessage("page"));
        Assert.Equal("settings", options.Selected?.Content);
        await options.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Saved.", options.Status);
        handler.Accepts = false;
        await options.SaveCommand.ExecuteAsync(null);
        Assert.Contains("did not accept", options.Status, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("page", "settings")]
    [InlineData("{PAGE}", "settings")]
    [InlineData("sample", "settings")]
    [InlineData("other", null)]
    public async Task ToolsOptionsOpensThePageItNames(string argument, string? expected)
    {
        await using var context = new ShellTestContext();
        Registry(context).Add(new ContributionSet { OptionsPages = [new ContributedOptionsPage("page", "Sample", "General", "Test", new OptionsHandler())] });

        await (context.Services.GetRequiredService<IIdeCommands>().RunAsync("Tools.Options", argument) ?? Task.CompletedTask);

        Assert.Equal(expected, context.Shell.Features.Extensions.Added.Options.Selected?.Content);
    }

    [Fact]
    public async Task AnInfoBarRunsItsActionAndTellsWhenItIsClosed()
    {
        await using var context = new ShellTestContext();
        var infoBars = context.Shell.Features.Extensions.Added.InfoBars;
        var ran = 0;
        var closed = 0;
        infoBars.Show(new InfoBarContribution("Restart?", InfoBarKind.Warning, "Test")
        {
            Actions =
            [
                new InfoBarAction("Restart", () =>
                {
                    ran++;
                    return Task.CompletedTask;
                })
            ],
            Closed = () => closed++
        });

        var item = Assert.Single(infoBars.Items);
        await infoBars.RunCommand.ExecuteAsync(item.Actions[0]);
        infoBars.CloseCommand.Execute(item);

        Assert.Equal((1, 1), (ran, closed));
        Assert.Empty(infoBars.Items);
    }

    private static IContributionRegistry Registry(ShellTestContext context) => context.Services.GetRequiredService<IContributionRegistry>();

    private static ContributedCommand Command(string title, ICommandHandler handler, params string[] shortcuts) =>
        new($"test:{title}", "Test", handler) { Title = title, Shortcuts = shortcuts };

    private sealed class Handler : ICommandHandler
    {
        public List<string> Ran { get; } = [];

        public Exception? Error { get; init; }

        public void Refresh(ContributedCommand command)
        {
        }

        public Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default)
        {
            Ran.Add(command.Title);
            return Error is null ? Task.CompletedTask : Task.FromException(Error);
        }
    }

    private sealed class PaneHandler : IPaneHandler
    {
        public Task<object> CreateAsync(ContributedPane pane, CancellationToken cancellationToken = default) => Task.FromResult<object>("content");
    }

    private sealed class OptionsHandler : IOptionsPageHandler
    {
        public bool Accepts { get; set; } = true;

        public Task<object> OpenAsync(CancellationToken cancellationToken = default) => Task.FromResult<object>("settings");

        public Task<bool> ApplyAsync(CancellationToken cancellationToken = default) => Task.FromResult(Accepts);

        public Task CancelAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
