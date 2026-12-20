using System.IO;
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
    private static async Task VerifyAgentsAsync(string root, MainWindow window, DockingManager manager, ShellViewModel shell)
    {
        var agents = shell.CodingAgents;
        await agents.InitializeAsync();
        await shell.OpenAgentsCommand.ExecuteAsync(null);
        await Idle();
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

        await shell.OpenSettingsCommand.ExecuteAsync(ShellViewModel.AgentsPage);
        await Idle();
        var settings = Descendants<SettingsView>(window).Single();
        var defaultAgent = Bound<ComboBox>(settings, ComboBox.SelectedItemProperty, "DefaultAgent");
        Assert.Same(agents, defaultAgent.DataContext);
        Assert.True(defaultAgent.IsVisible);
        var toggle = Bound<CheckBox>(settings, CheckBox.IsCheckedProperty, "ConnectToTools");
        Assert.Equal(agents.ConnectToTools, toggle.IsChecked);
        // One editable row for each agent, so every command line WpfStudio uses can be changed without a new release.
        Assert.Equal(agents.Agents.Count, Descendants<TextBox>(settings).Count(text => System.Windows.Data.BindingOperations.GetBinding(text, TextBox.TextProperty)?.Path.Path == "Arguments"));
        Screenshot((FrameworkElement)window.Content, Path.Combine(root, "artifacts/screenshots/settings-coding-agents.png"));
        shell.CloseSettingsCommand.Execute(null);
        await Idle();
    }
}
