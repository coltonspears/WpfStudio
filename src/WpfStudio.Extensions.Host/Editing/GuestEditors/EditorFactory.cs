using System.ComponentModel.Composition;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Sessions;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// Makes editors for extensions that work with the newer form of them.
/// </summary>
[Export(typeof(ITextEditorFactoryService))]
internal sealed class EditorFactory : ObservableRecipient, ITextEditorFactoryService, IRecipient<ViewOpenedMessage>
{
    private readonly Lazy<EditorOpener> _editors;
    private readonly ITextBufferFactoryService _buffers;

    /// <summary>
    /// Waits for an extension that wants an editor.
    /// </summary>
    /// <param name="editors">Opens them.</param>
    /// <param name="buffers">Makes texts.</param>
    /// <param name="messenger">Tells of new editors.</param>
    [ImportingConstructor]
    public EditorFactory(Lazy<EditorOpener> editors, ITextBufferFactoryService buffers, IMessenger messenger)
        : base(messenger)
    {
        _editors = editors;
        _buffers = buffers;
        IsActive = true;
    }

    /// <inheritdoc/>
    public event EventHandler<TextViewCreatedEventArgs>? TextViewCreated;

    /// <inheritdoc/>
    public ITextViewRoleSet NoRoles { get; } = new RoleSet();

    /// <inheritdoc/>
    public ITextViewRoleSet AllPredefinedRoles => RoleSet.Document;

    /// <inheritdoc/>
    public ITextViewRoleSet DefaultRoles => RoleSet.Usual;

    /// <inheritdoc/>
    public IWpfTextView CreateTextView(ITextViewModel viewModel, ITextViewRoleSet roles, IEditorOptions parentOptions) => ReferenceEquals(viewModel.EditBuffer, viewModel.VisualBuffer)
        ? CreateTextView(viewModel.EditBuffer, roles, parentOptions)
        : throw new NotSupportedException("In WpfStudio an editor can't show another text than the one that is typed into.");

    /// <inheritdoc/>
    public IWpfTextView CreateTextView(ITextDataModel dataModel, ITextViewRoleSet roles, IEditorOptions parentOptions) => CreateTextView(dataModel.DataBuffer, roles, parentOptions);

    /// <inheritdoc/>
    public IWpfTextView CreateTextView(ITextBuffer textBuffer, ITextViewRoleSet roles, IEditorOptions parentOptions) => _editors.Value.Open(new EditorOrder(textBuffer, roles)
    {
        ParentOptions = parentOptions
    });

    /// <inheritdoc/>
    public IWpfTextView CreateTextView(ITextBuffer textBuffer, ITextViewRoleSet roles) => _editors.Value.Open(new EditorOrder(textBuffer, roles));

    /// <inheritdoc/>
    public IWpfTextView CreateTextView(ITextBuffer textBuffer) => CreateTextView(textBuffer, DefaultRoles);

    /// <inheritdoc/>
    public IWpfTextView CreateTextView() => CreateTextView(_buffers.CreateTextBuffer());

    /// <inheritdoc/>
    public IWpfTextViewHost CreateTextViewHost(IWpfTextView wpfTextView, bool setFocus)
    {
        if (!wpfTextView.Properties.TryGetProperty<IWpfTextViewHost>(typeof(IWpfTextViewHost), out var host))
        {
            throw new ArgumentException("This is not an editor of WpfStudio.", nameof(wpfTextView));
        }

        if (setFocus)
        {
            FocusOnceShown(host.HostControl);
        }

        return host;
    }

    /// <inheritdoc/>
    public ITextViewRoleSet CreateTextViewRoleSet(IEnumerable<string> roles) => new RoleSet(roles);

    /// <inheritdoc/>
    public ITextViewRoleSet CreateTextViewRoleSet(params string[] roles) => new RoleSet(roles);

    /// <inheritdoc/>
    public void Receive(ViewOpenedMessage message) => TextViewCreated?.Invoke(this, new TextViewCreatedEventArgs(message.View));

    private static void FocusOnceShown(FrameworkElement host)
    {
        if (host.IsLoaded)
        {
            host.Focus();
        }
        else
        {
            host.Loaded += OnLoaded;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement host)
        {
            host.Loaded -= OnLoaded;
            host.Focus();
        }
    }
}
