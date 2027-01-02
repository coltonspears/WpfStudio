using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Editor;

/// <summary>
/// Goes from the older form of editors and texts to the newer one and back.
/// </summary>
public interface IVsEditorAdaptersFactoryService
{
    [Support(ApiSupport.Unsupported, "Only files have code windows. An editor for another text works.")]
    IVsCodeWindow CreateVsCodeWindowAdapter(IServiceProvider serviceProvider);

    IVsTextBuffer CreateVsTextBufferAdapter(IServiceProvider serviceProvider);

    IVsTextBuffer CreateVsTextBufferAdapter(IServiceProvider serviceProvider, IContentType contentType);

    IVsTextBuffer CreateVsTextBufferAdapterForSecondaryBuffer(IServiceProvider serviceProvider, ITextBuffer secondaryBuffer);

    IVsTextView CreateVsTextViewAdapter(IServiceProvider serviceProvider);

    IVsTextView CreateVsTextViewAdapter(IServiceProvider serviceProvider, ITextViewRoleSet roles);

    IVsTextBuffer GetBufferAdapter(ITextBuffer textBuffer);

    ITextBuffer GetDataBuffer(IVsTextBuffer bufferAdapter);

    ITextBuffer GetDocumentBuffer(IVsTextBuffer bufferAdapter);

    IVsTextView GetViewAdapter(ITextView textView);

    IWpfTextView GetWpfTextView(IVsTextView viewAdapter);

    IWpfTextViewHost GetWpfTextViewHost(IVsTextView viewAdapter);

    [Support(ApiSupport.Unsupported, "A text keeps the buffer that it was made with.")]
    void SetDataBuffer(IVsTextBuffer bufferAdapter, ITextBuffer dataBuffer);
}
