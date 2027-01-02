using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Editor;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Editing.Sessions;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// Brings what extensions of the newer model add to editors into each of them.
/// </summary>
internal sealed class ModelEditors : ObservableRecipient, IRecipient<ViewOpenedMessage>
{
    private readonly DocumentKinds _kinds;
    private readonly List<EditorGuest> _guests = [];
    private readonly List<EditorView> _views = [];

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="kinds">The kinds of files.</param>
    /// <param name="messenger">Tells of editors.</param>
    public ModelEditors(DocumentKinds kinds, IMessenger messenger)
        : base(messenger)
    {
        _kinds = kinds;
        IsActive = true;
    }

    /// <summary>
    /// Adds what an extension has for editors.
    /// </summary>
    /// <param name="parts">The extension's objects.</param>
    /// <param name="extensibility">What the extension can use.</param>
    /// <param name="work">Calls the extension.</param>
    public void Add(IReadOnlyList<ITextViewExtension> parts, VisualStudioExtensibility extensibility, SerialWork work)
    {
        if (parts.Count == 0)
        {
            return;
        }

        foreach (var guest in parts.Select(part => new EditorGuest(part, work)))
        {
            _guests.Add(guest);
            foreach (var view in _views)
            {
                Bring(guest, view);
            }
        }

        // Editors only get ready for extensions once there is one that wants something of them.
        Messenger.Send(new EditorPartsAddedMessage());
    }

    /// <inheritdoc/>
    public void Receive(ViewOpenedMessage message)
    {
        var view = message.View;
        _views.Add(view);
        view.Closed += (_, _) => _views.Remove(view);
        foreach (var guest in _guests)
        {
            Bring(guest, view);
        }
    }

    private void Bring(EditorGuest guest, EditorView view)
    {
        if (_kinds.Fits(view.Text.File.Path, guest.Part.TextViewExtensionConfiguration?.AppliesTo))
        {
            _ = new GuestLink(guest, view);
        }
    }
}
