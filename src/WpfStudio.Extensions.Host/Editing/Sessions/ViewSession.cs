using System.Collections.ObjectModel;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensions.Host.Editing.Adapters;
using WpfStudio.Extensions.Host.Editing.Commands;
using WpfStudio.Extensions.Host.Editing.Input;
using WpfStudio.Extensions.Host.Editing.Languages;
using WpfStudio.Extensions.Host.Editing.Languages.Regions;
using WpfStudio.Extensions.Host.Editing.Margins;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Tags;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Sessions;

/// <summary>
/// Everything that extensions have to do with one editor, from the time it shows a text until it shows another.
/// </summary>
internal sealed class ViewSession : IDisposable
{
    private readonly SessionParts _parts;
    private readonly List<IDisposable> _held = [];

    /// <summary>
    /// Lets the extensions in, in the order in which Visual Studio does.
    /// </summary>
    /// <param name="site">The editor.</param>
    /// <param name="subject">What it shows.</param>
    /// <param name="parts">What it takes.</param>
    public ViewSession(EditorSite site, ViewSubject subject, SessionParts parts)
    {
        _parts = parts;
        var guests = parts.Guests;
        View = new EditorView(site.Editor, subject.Text, subject.Roles, parts.View);
        View.Text.Editors.Add(View.Editor);
        if (subject.Prepare is { } prepare)
        {
            _held.Add(prepare(View));
        }

        Settings = new ViewSettings(View, site.Document, parts.View.Classifications);
        _held.Add(Settings);
        Input = new CommandInput(View, parts);
        _held.Add(Input);
        if (subject.Older is { } older)
        {
            Older = older.View;
            Older.Attach(View, older.Lines, Chain);
            View.Properties[typeof(IVsTextView)] = Older;
        }

        guests.Call(guests.PlainConnections, View, listener => listener.SubjectBuffersConnected(View, ConnectionReason.TextViewLifetime, Buffers));
        guests.Call(guests.Connections, View, listener => listener.SubjectBuffersConnected(View, ConnectionReason.TextViewLifetime, new Collection<ITextBuffer>([.. Buffers])));
        guests.Call(guests.PlainListeners, View, listener => listener.TextViewCreated(View));
        guests.Call(guests.Listeners, View, listener => listener.TextViewCreated(View));

        _held.Add(new ViewTags(View, parts.View));
        var host = new EditorViewHost(View, site, parts.View, guests);
        _held.Add(host);
        View.Properties[typeof(IWpfTextViewHost)] = host;
        _held.Add(MouseEvents.Relay(View.VisualElement, guests.Make(guests.Mice, View, provider => provider.GetAssociatedProcessor(View)), guests.Guard));
        _held.Add(KeyEvents.Relay(View.Editor, guests.Make(guests.Keys, View, provider => provider.GetAssociatedProcessor(View)), guests.Guard));
        _held.Add(new FocusRelay(View.VisualElement, View.Area));
        if (site.Frame is { } frame)
        {
            _held.Add(new FocusRelay(frame, View.Area));
        }

        _held.Add(new DropForwarder(View, guests));
        _held.Add(new IndentRelay(View, parts.Indents));
        _held.Add(new GuestRegions(View, site.Document, parts.Languages.Regions));
        if (Older is not null)
        {
            guests.Call(guests.OlderListeners, View, listener => listener.VsTextViewCreated(Older));
        }
    }

    /// <summary>
    /// The editor as extensions see it.
    /// </summary>
    public EditorView View { get; }

    /// <summary>
    /// The editor in its older form. Null when it has none.
    /// </summary>
    public TextViewAdapter? Older { get; }

    /// <summary>
    /// How the editor is set up.
    /// </summary>
    public ViewSettings Settings { get; }

    /// <summary>
    /// Takes what the user does to the extensions.
    /// </summary>
    public CommandInput Input { get; }

    /// <summary>
    /// Takes commands to the extensions.
    /// </summary>
    public CommandChain Chain => Input.Chain;

    /// <summary>
    /// What extensions know about code.
    /// </summary>
    public LanguageParts Languages => _parts.Languages;

    private ReadOnlyCollection<ITextBuffer> Buffers => new([View.TextBuffer]);

    /// <summary>
    /// Ends something together with this.
    /// </summary>
    /// <param name="part">What ends.</param>
    public void Hold(IDisposable part) => _held.Add(part);

    /// <inheritdoc/>
    public void Dispose()
    {
        var guests = _parts.Guests;
        guests.Call(guests.Connections, View, listener => listener.SubjectBuffersDisconnected(View, ConnectionReason.TextViewLifetime, new Collection<ITextBuffer>([.. Buffers])));
        guests.Call(guests.PlainConnections, View, listener => listener.SubjectBuffersDisconnected(View, ConnectionReason.TextViewLifetime, Buffers));
        View.Close();
        for (var index = _held.Count - 1; index >= 0; index--)
        {
            _held[index].Dispose();
        }

        _held.Clear();
        View.Text.Editors.Remove(View.Editor);
    }
}
