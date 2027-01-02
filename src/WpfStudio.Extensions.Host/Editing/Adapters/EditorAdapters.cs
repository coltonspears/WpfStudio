using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.GuestEditors;
using WpfStudio.Extensions.Host.Editing.Views;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;

namespace WpfStudio.Extensions.Host.Editing.Adapters;

/// <summary>
/// Goes from the older form of editors and texts to the newer one and back, and makes both for extensions.
/// </summary>
/// <param name="editors">Opens editors.</param>
/// <param name="buffers">Makes texts.</param>
[Export(typeof(IVsEditorAdaptersFactoryService))]
[method: ImportingConstructor]
internal sealed class EditorAdapters(EditorOpener editors, ITextBufferFactoryService buffers) : IVsEditorAdaptersFactoryService
{
    /// <inheritdoc/>
    public IVsCodeWindow CreateVsCodeWindowAdapter(IOleServiceProvider serviceProvider) =>
        throw new NotSupportedException("WpfStudio has code windows only for files. CreateVsTextViewAdapter makes an editor for other texts.");

    /// <inheritdoc/>
    public IVsTextBuffer CreateVsTextBufferAdapter(IOleServiceProvider serviceProvider) => CreateVsTextBufferAdapter(serviceProvider, buffers.TextContentType);

    /// <inheritdoc/>
    public IVsTextBuffer CreateVsTextBufferAdapter(IOleServiceProvider serviceProvider, IContentType contentType) => editors.Texts.MakeDataOf(buffers.CreateTextBuffer(contentType));

    /// <inheritdoc/>
    public IVsTextBuffer CreateVsTextBufferAdapterForSecondaryBuffer(IOleServiceProvider serviceProvider, ITextBuffer secondaryBuffer) => editors.Texts.MakeDataOf(secondaryBuffer);

    /// <inheritdoc/>
    public IVsTextView CreateVsTextViewAdapter(IOleServiceProvider serviceProvider) => CreateVsTextViewAdapter(serviceProvider, RoleSet.Usual);

    /// <inheritdoc/>
    public IVsTextView CreateVsTextViewAdapter(IOleServiceProvider serviceProvider, ITextViewRoleSet roles) => new TextViewAdapter(new ViewStarter(editors, roles));

    /// <inheritdoc/>
    public IVsTextBuffer? GetBufferAdapter(ITextBuffer textBuffer) => editors.Texts.FindDataOf(textBuffer);

    /// <inheritdoc/>
    public ITextBuffer? GetDataBuffer(IVsTextBuffer bufferAdapter) => GetDocumentBuffer(bufferAdapter);

    /// <inheritdoc/>
    public ITextBuffer? GetDocumentBuffer(IVsTextBuffer bufferAdapter) => editors.Texts.BufferOf(bufferAdapter);

    /// <inheritdoc/>
    public IVsTextView? GetViewAdapter(ITextView textView) => textView.Properties.TryGetProperty<IVsTextView>(typeof(IVsTextView), out var adapter) ? adapter : null;

    /// <inheritdoc/>
    public IWpfTextView? GetWpfTextView(IVsTextView viewAdapter) => (viewAdapter as TextViewAdapter)?.View;

    /// <inheritdoc/>
    public IWpfTextViewHost? GetWpfTextViewHost(IVsTextView viewAdapter) =>
        viewAdapter is TextViewAdapter { View: { } view } && view.Properties.TryGetProperty<IWpfTextViewHost>(typeof(IWpfTextViewHost), out var host) ? host : null;

    /// <inheritdoc/>
    public void SetDataBuffer(IVsTextBuffer bufferAdapter, ITextBuffer dataBuffer) =>
        throw new NotSupportedException("In WpfStudio a text keeps the buffer that it was made with.");
}
