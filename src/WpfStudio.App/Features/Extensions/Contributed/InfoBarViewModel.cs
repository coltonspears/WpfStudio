using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// One message across the top of the window.
/// </summary>
public sealed class InfoBarViewModel : ObservableObject
{
    private readonly InfoBarContribution _infoBar;

    /// <summary>
    /// Creates the message.
    /// </summary>
    public InfoBarViewModel(InfoBarContribution infoBar)
    {
        _infoBar = infoBar;
    }

    /// <summary>
    /// The message.
    /// </summary>
    public string Text => _infoBar.Text;

    /// <summary>
    /// The name of the extension it comes from.
    /// </summary>
    public string Owner => _infoBar.Owner;

    /// <summary>
    /// The icon for how serious it is.
    /// </summary>
    public string Icon => _infoBar.Kind switch
    {
        InfoBarKind.Error   => "Error",
        InfoBarKind.Warning => "Warning",
        _                   => "Info"
    };

    /// <summary>
    /// What the user can do about it.
    /// </summary>
    public IReadOnlyList<InfoBarAction> Actions => _infoBar.Actions;

    /// <summary>
    /// Tells the extension that the user closed the message.
    /// </summary>
    public void NotifyClosed() => _infoBar.Closed?.Invoke();
}
