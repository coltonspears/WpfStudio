using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AvalonDock;
using AvalonDock.Layout;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.ViewModels;
using WpfStudio.App.Views;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>
    /// The Agents pane where ColtonGPT was, and its Settings page. No session starts here: that would need an agent's
    /// program on the machine, and the session logic has its own tests with a fake program in Shell.Tests.
    /// </summary>
    private static async Task VerifyAgentsAsync(string root, string data, MainWindow window, DockingManager manager, ShellViewModel shell)
    {
        var agents = shell.CodingAgents;
        await agents.InitializeAsync();
        await shell.OpenAgentsCommand.ExecuteAsync(null); await Idle();
        var anchorable = manager.Layout.Descendents().OfType<LayoutAnchorable>().Single(t => t.ContentId == "Agents");
        Assert.True(anchorable.IsSelected);
        Assert.Equal("Agents", anchorable.Title);
        var pane = Assert.IsType<AgentsPane>(anchorable.Content);
        Assert.Same(agents, pane.DataContext);
        Assert.True(pane.IsVisible && pane.ActualWidth > 200);
        var picker = Descendants<ComboBox>(pane).Single(combo => AutomationProperties.GetName(combo) == "Agent");
        Assert.Same(agents.Agents, picker.ItemsSource);
        Assert.Same(agents.DefaultAgent, picker.SelectedItem);
        Assert.Contains(agents.Agents, item => item.Id == WpfStudio.Core.Agents.AgentCatalog.ClaudeCode);
        Assert.Empty(agents.Sessions);
        Screenshot(pane, Path.Combine(root, "artifacts/screenshots/agents.png"));

        await VerifyConversationsAsync(data, agents, pane);

        await shell.OpenSettingsCommand.ExecuteAsync(ShellViewModel.AgentsPage); await Idle();
        var settings = Descendants<SettingsView>(window).Single();
        var defaultAgent = Bound<ComboBox>(settings, ComboBox.SelectedItemProperty, "DefaultAgent");
        Assert.Same(agents, defaultAgent.DataContext);
        Assert.True(defaultAgent.IsVisible);
        var toggle = Bound<CheckBox>(settings, CheckBox.IsCheckedProperty, "ConnectToTools");
        Assert.Equal(agents.ConnectToTools, toggle.IsChecked);
        // One editable row for each agent, so every command line WpfStudio uses can be changed without a new release.
        Assert.Equal(agents.Agents.Count, Descendants<TextBox>(settings).Count(text => System.Windows.Data.BindingOperations.GetBinding(text, TextBox.TextProperty)?.Path.Path == "Arguments"));
        Screenshot((FrameworkElement)window.Content, Path.Combine(root, "artifacts/screenshots/settings-coding-agents.png"));
        shell.CloseSettingsCommand.Execute(null); await Idle();
    }

    /// <summary>
    /// Opening the history lists the conversations again: the agents write them while the pane is already on screen.
    /// </summary>
    private static async Task VerifyConversationsAsync(string data, CodingAgentsViewModel agents, AgentsPane pane)
    {
        var conversations = agents.Conversations;
        conversations.IsEverywhere = true;
        await UntilAsync(() => !conversations.RefreshCommand.IsRunning, "the first listing of the conversations");
        Assert.Empty(conversations.Conversations);
        var file = Path.Combine(data, "home", ".claude", "projects", "Shop", "11111111-1111-1111-1111-111111111111.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file) ?? "");
        var prompt = new
        {
            type = "user",
            message = new
            {
                content = "Fix the login"
            },
            cwd = data,
            timestamp = DateTimeOffset.Now
        };
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(prompt) + Environment.NewLine);

        agents.IsHistoryShown = true;
        await UntilAsync(() => conversations.Conversations.Count == 1, "the conversation written since the pane was shown");
        await Idle();

        var list = Descendants<ListBox>(pane).Single(list => AutomationProperties.GetName(list) == "Conversations");
        Assert.True(list.IsVisible);
        Assert.Contains(Descendants<TextBlock>(list), text => text.Text == "Fix the login");

        agents.IsHistoryShown = false;
        conversations.IsEverywhere = false;
        await Idle();
    }
}
