using System.IO;
using System.Windows;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensions.Host.Editing.Adapters;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// The tab of a text file, which has one editor or two.
/// </summary>
/// <param name="data">The file.</param>
/// <param name="views">The editors.</param>
internal sealed class CodeWindow(TextDocumentData data, Lazy<ITextViews> views) : IVsCodeWindow
{
    /// <summary>
    /// The file.
    /// </summary>
    public TextDocumentData Data => data;

    /// <summary>
    /// The editor that was used last, or null while there is none.
    /// </summary>
    public FrameworkElement? Editor => GetLastActiveView(out var view) == VSConstants.S_OK ? (view as TextViewAdapter)?.View?.VisualElement : null;

    /// <inheritdoc/>
    public int Close() => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int GetBuffer(out IVsTextLines ppBuffer)
    {
        ppBuffer = data;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetBuffer(IVsTextLines pBuffer) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int GetEditorCaption(READONLYSTATUS dwReadOnly, out string pbstrEditorCaption)
    {
        pbstrEditorCaption = Path.GetFileName(data.Document.Path);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetBaseEditorCaption(string[] pszBaseEditorCaption) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int GetLastActiveView(out IVsTextView? ppView)
    {
        var all = views.Value.Of(data.Document.Path);
        ppView = views.Value.Active is { } active && all.Contains(active) ? active : all.FirstOrDefault();

        return Answer(ppView);
    }

    /// <inheritdoc/>
    public int GetPrimaryView(out IVsTextView? ppView)
    {
        ppView = views.Value.Of(data.Document.Path).FirstOrDefault();

        return Answer(ppView);
    }

    /// <inheritdoc/>
    public int GetSecondaryView(out IVsTextView? ppView)
    {
        ppView = views.Value.Of(data.Document.Path).Skip(1).FirstOrDefault();

        return Answer(ppView);
    }

    /// <inheritdoc/>
    public int GetViewClassID(out Guid pclsidView)
    {
        pclsidView = Guid.Empty;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetViewClassID(ref Guid clsidView) => VSConstants.S_OK;

    private static int Answer(IVsTextView? view) => view is null ? VSConstants.E_FAIL : VSConstants.S_OK;
}
