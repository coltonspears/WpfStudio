using System.ComponentModel.Composition;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Types a second asterisk after the first, and turns a tab at the end of "cw" into a whole line, as snippets in older extensions do.
/// </summary>
/// <param name="adapters">Finds the newer form of an editor.</param>
[Export(typeof(IVsTextViewCreationListener))]
[ContentType("text")]
[TextViewRole(PredefinedTextViewRoles.Editable)]
[method: ImportingConstructor]
internal sealed class PairFilter(IVsEditorAdaptersFactoryService adapters) : IVsTextViewCreationListener
{
    /// <inheritdoc/>
    public void VsTextViewCreated(IVsTextView textViewAdapter)
    {
        var view = adapters.GetWpfTextView(textViewAdapter);
        var filter = new Filter(view);
        textViewAdapter.AddCommandFilter(filter, out var next);
        filter.Next = next;
    }

    private sealed class Filter(IWpfTextView view) : IOleCommandTarget
    {
        public IOleCommandTarget? Next { get; set; }

        public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, nint pvaIn, nint pvaOut)
        {
            if (pguidCmdGroup == VSConstants.VSStd2K && nCmdID == (uint)VSConstants.VSStd2KCmdID.TAB && TryExpand())
            {
                return VSConstants.S_OK;
            }

            var result = Next!.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut);
            if (pguidCmdGroup == VSConstants.VSStd2K
                && nCmdID == (uint)VSConstants.VSStd2KCmdID.TYPECHAR
                && (char)(ushort)Marshal.GetObjectForNativeVariant(pvaIn)! == '*')
            {
                var caret = view.Caret.Position.BufferPosition;
                view.TextBuffer.Insert(caret, "*");
                view.Caret.MoveTo(new SnapshotPoint(view.TextSnapshot, caret));
            }

            return result;
        }

        public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, nint pCmdText) => Next!.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText);

        private bool TryExpand()
        {
            var caret = view.Caret.Position.BufferPosition;
            if (caret.Position < 2 || view.TextSnapshot.GetText(caret - 2, 2) != "cw")
            {
                return false;
            }

            view.TextBuffer.Replace(new Span(caret - 2, 2), "Console.WriteLine();");

            return true;
        }
    }
}
