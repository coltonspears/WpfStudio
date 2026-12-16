using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.ViewModels;
using WpfStudio.Mcp;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>
    /// A start builds what it shows and nothing else. A closed overlay or banner has no visual tree: its templates were
    /// never applied and its text never measured. No retained pane has a view. No MCP tool was built to be named on a
    /// settings page nobody has opened. Each of these used to be done before the window could appear, on every start.
    /// </summary>
    private static void VerifyStartBuildsOnlyWhatItShows(MainWindow window, ShellViewModel shell, ToolBuilds tools)
    {
        var root = (Panel)window.FindName("Root");
        var overlays = root.Children.OfType<FrameworkElement>().Where(element => element.Visibility == Visibility.Collapsed).ToArray();
        Assert.Equal(7, overlays.Length);
        var banners = root.Children.OfType<DockPanel>().SelectMany(panel => panel.Children.OfType<FrameworkElement>()).Where(element => element.Visibility == Visibility.Collapsed);
        foreach (var closed in overlays.Concat(banners)) Assert.Empty(Descendants<TextBlock>(closed));
        // The designer's pane filters its model's properties from the moment it exists.
        Assert.Null(CollectionViewSource.GetDefaultView(shell.Designer.Properties).Filter);
        Assert.Equal(0, tools.Count);
    }

    /// <summary>Counts how often the MCP tools are built, and leaves what the Agents page lists as it is.</summary>
    private sealed class ToolBuilds
    {
        public int Count { get; private set; }

        public void Watch(IServiceCollection services)
        {
            for (var index = 0; index < services.Count; index++)
            {
                if (services[index] is not { ImplementationType: { } provider } registration || registration.ServiceType != typeof(IMcpToolProvider)) continue;
                services[index] = ServiceDescriptor.Singleton<IMcpToolProvider>(container => new Counted((IMcpToolProvider)ActivatorUtilities.CreateInstance(container, provider), this));
            }
        }

        private sealed class Counted(IMcpToolProvider inner, ToolBuilds builds) : IMcpToolProvider, IAsyncDisposable
        {
            public string Id => inner.Id;
            public string Title => inner.Title;
            public string Summary => inner.Summary;
            public string? Instructions => inner.Instructions;
            public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) { builds.Count++; return inner.CreateTools(options); }
            public ValueTask DisposeAsync() => inner is IAsyncDisposable disposable ? disposable.DisposeAsync() : ValueTask.CompletedTask;
        }
    }
}
