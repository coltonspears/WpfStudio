using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.VisualStudio.Extensibility.UI;
using Microsoft.VisualStudio.Extensibility.VSSdkCompatibility;
using Microsoft.VisualStudio.RpcContracts.RemoteUI;
using Microsoft.VisualStudio.Shell;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.NewModel.Windows;

/// <summary>
/// Makes what extensions describe as XAML. Visual Studio sends the data behind it from one process to the other. Here the XAML is
/// bound to the extension's own objects.
/// </summary>
internal static class RemoteView
{
    /// <summary>
    /// Makes the element to show.
    /// </summary>
    /// <param name="control">What the extension describes.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public static async Task<FrameworkElement> MakeAsync(IRemoteUserControl control, CancellationToken cancellationToken = default)
    {
        if (control is WpfControlWrapper wrapper)
        {
            return wrapper.Element;
        }

        if (control is not RemoteUserControl remote)
        {
            throw new NotSupportedException($"WpfStudio can't show a {control.GetType().Name}.");
        }

        var xaml = await Task.Run(() => remote.GetXamlAsync(cancellationToken), cancellationToken);
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        return Make(remote, xaml);
    }

    private static ContentPresenter Make(RemoteUserControl remote, string xaml)
    {
        var view = new ContentPresenter
        {
            Content = remote.DataContext,
            ContentTemplate = (DataTemplate)XamlReader.Parse(xaml)
        };
        foreach (var dictionary in remote.Resources)
        {
            view.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(dictionary));
        }

        view.Loaded += OnLoaded;

        return view;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            view.Loaded -= OnLoaded;
            _ = Task.Run(() => remote.ControlLoadedAsync(CancellationToken.None));
        }
    }
}
