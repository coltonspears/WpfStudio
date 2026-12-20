using System.IO;
using System.Windows;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Projects;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>Opens the sample's properties, lays out every page with its rows, and closes again without writing anything.</summary>
    private static async Task VerifyProjectPropertiesAsync(string root, MainWindow window, ShellViewModel shell)
    {
        var projectPath = Path.Combine(root, "samples/CounterApp/CounterApp.csproj");
        var before = File.ReadAllText(projectPath);
        await shell.OpenProjectPropertiesCommand.ExecuteAsync(null);
        await Idle();
        var properties = shell.ProjectProperties;
        Assert.True(properties.IsOpen);
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            while (properties.IsLoading) await Task.Delay(20, deadline.Token);
        Assert.True(properties.IsLoaded, properties.LoadError);
        Assert.Equal("CounterApp", properties.SelectedProject?.Name);
        foreach (var page in properties.Pages)
        {
            properties.SelectedPage = page;
            await Idle();
            if (page != ProjectPropertyCatalog.DebugPage) Assert.NotEmpty(properties.PageRows);
            Screenshot((FrameworkElement)window.Content, Path.Combine(root, $"artifacts/screenshots/project-properties-{page.ToLowerInvariant()}.png"));
        }
        properties.SelectedPage = ProjectPropertyCatalog.ApplicationPage;
        Assert.False(properties.HasChanges);
        Assert.True(await properties.CloseAsync());
        Assert.False(properties.IsOpen);
        Assert.Equal(before, File.ReadAllText(projectPath));
    }
}
