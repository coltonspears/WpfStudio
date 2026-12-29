using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WpfStudio.Contracts;

namespace WpfStudio.App.Controls;

/// <summary>Going to a place in the text: a definition, a line, a problem, where the debugger stopped.</summary>
public sealed partial class EditorSurface
{
    /// <summary>
    /// Shows the caret with the code around it: in the middle when its line was out of view or at the very edge, and without
    /// scrolling when it was well in view.
    /// </summary>
    internal void RevealCaret()
    {
        CentreCaretUnlessInView();
        TextArea.Caret.BringCaretToView();
        // Lines count as one row each until they are laid out. Rows of references above the target then push it down, and off a low editor.
        double shown = TextArea.TextView.VerticalOffset;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!IsScrolledFrom(shown)) CentreCaretUnlessInView();
        }).Task.Forget();
    }

    /// <summary>Somebody has scrolled since. The layout moves the view too, up to the end of the text when it was past that.</summary>
    private bool IsScrolledFrom(double offset)
    {
        var view = TextArea.TextView;
        bool atEnd = view.VerticalOffset + view.ActualHeight >= view.DocumentHeight - 1;
        return Math.Abs(view.VerticalOffset - offset) > 1 && !(atEnd && view.VerticalOffset < offset);
    }

    private void CentreCaretUnlessInView()
    {
        var view = TextArea.TextView;
        double row = view.DefaultLineHeight, height = view.ActualHeight;
        if (height < row * 3 || TextArea.Caret.Line > Document.LineCount) return;
        double top = view.GetVisualTopByDocumentLine(TextArea.Caret.Line);
        // The strip with the enclosing scopes covers the first rows, and a line at the bottom has nothing of what follows it.
        double margin = Math.Min(row * 3, height / 4);
        bool atStart = view.VerticalOffset < 1, inView = (atStart || top >= view.VerticalOffset + margin) && top + row <= view.VerticalOffset + height - margin;
        bool atEnd = view.VerticalOffset + height >= view.DocumentHeight - 1 && top >= view.VerticalOffset + margin;
        if (inView || atEnd) return;
        ((IScrollInfo)TextArea).SetVerticalOffset(Math.Max(0, top - (height - row) / 2));
    }
}
