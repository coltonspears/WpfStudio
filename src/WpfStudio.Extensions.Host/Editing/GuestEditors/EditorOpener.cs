using System.ComponentModel.Composition;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Commands;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Sessions;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// Opens editors for extensions. All parts of extensions see them as they see the editors of files.
/// </summary>
[Export]
internal sealed class EditorOpener
{
    /// <summary>
    /// The texts in them.
    /// </summary>
    [Import]
    public required GuestTexts Texts { get; init; }

    /// <summary>
    /// What it takes to let extensions into an editor.
    /// </summary>
    [Import]
    public required Lazy<SessionParts> Parts { get; init; }

    /// <summary>
    /// Makes the editors look like those of the window.
    /// </summary>
    [Import]
    public required IEditorMaker Maker { get; init; }

    /// <summary>
    /// Shows what extensions say about a place in the text.
    /// </summary>
    [Import]
    public required IToolTipService Tips { get; init; }

    /// <summary>
    /// Shows the parameters of a call.
    /// </summary>
    [Import]
    public required ISignatureHelpBroker Signatures { get; init; }

    /// <summary>
    /// Takes what goes wrong in extensions.
    /// </summary>
    [Import]
    public required ITroubles Troubles { get; init; }

    /// <summary>
    /// Tells of new editors.
    /// </summary>
    [Import]
    public required IMessenger Messenger { get; init; }

    /// <summary>
    /// Opens an editor. It isn't on the screen until the extension puts it there.
    /// </summary>
    /// <param name="order">What the extension wants.</param>
    public EditorView Open(EditorOrder order)
    {
        var text = Texts.Of(order.Buffer);
        var editor = Maker.Create();
        editor.Document = text.Document;
        var frame = new EditorFrame(editor);
        var site = new EditorSite(editor, text.File, frame.Surroundings)
        {
            Frame = frame
        };
        GuestOptions? options = null;
        var session = new ViewSession(
            site,
            new ViewSubject(text)
            {
                Older = order.Older,
                Roles = order.Roles,
                Prepare = view => options = Prepare(view, order)
            },
            Parts.Value);

        // The edges are there only now.
        options?.Apply();
        Equip(session);
        session.View.Closed += (_, _) => session.Dispose();
        Messenger.Send(new ViewOpenedMessage(session.View));

        return session.View;
    }

    private static GuestOptions Prepare(EditorView view, EditorOrder order)
    {
        if (order.ParentOptions is { } parent)
        {
            view.Options.Parent = parent;
        }

        order.SetUp(view.Options);
        if (view.Text.File is GuestText text)
        {
            text.Views.Add(view);
            view.Closed += (_, _) => text.Views.Remove(view);
        }

        if (view.Text.File.IsReadOnly)
        {
            view.Options.SetOptionValue(DefaultTextViewOptions.ViewProhibitUserInputId, true);
        }

        return new GuestOptions(view);
    }

    // For the editors of files the window does this itself.
    private void Equip(ViewSession session)
    {
        var view = session.View;
        session.Hold(new GuestKeys(view, session.Chain));
        session.Hold(new GuestTips(view, session.Languages.Hovers, Tips, Troubles));
        session.Input.Own[EditorCommands.ShowParameters] = () => Signatures.TriggerSignatureHelp(view);
        if (session.Languages.Completions.Of(view) is { } completion)
        {
            var lists = new GuestLists(view, completion, Maker, Troubles);
            session.Hold(lists);
            session.Input.Own[EditorCommands.Complete] = lists.Show;
            session.Input.Own[EditorCommands.ShowMembers] = lists.Show;
        }
    }
}
