using System.ComponentModel.Composition;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Text;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Loading;

namespace WpfStudio.Extensions.Host.Editing.Parts;

/// <summary>
/// Reports what goes wrong in the parts of extensions.
/// </summary>
/// <param name="messenger">Takes the reports.</param>
[Export(typeof(IExtensionErrorHandler))]
[method: ImportingConstructor]
internal sealed class ErrorHandler(IMessenger messenger) : IExtensionErrorHandler
{
    private readonly HashSet<string> _told = [];

    /// <inheritdoc/>
    public void HandleError(object? sender, Exception exception)
    {
        // What fails in an editor fails again with every key. Telling it once is enough.
        if (_told.Add($"{exception.GetType()}{exception.StackTrace}"))
        {
            messenger.Send(new ExtensionTroubleMessage(Owners.Of(exception) ?? Owners.Of(sender?.GetType().Assembly) ?? "An extension", exception));
        }
    }
}
