using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Changes the lines of an editor each time those of another one change, and then asks for them.
/// </summary>
internal sealed class LineAsker
{
    private readonly EditorView _other;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="view">The editor to follow.</param>
    /// <param name="other">The editor that is asked for its lines.</param>
    public LineAsker(EditorView view, EditorView other)
    {
        _other = other;
        view.LayoutChanged += OnLayoutChanged;
    }

    /// <summary>
    /// How often the lines have changed.
    /// </summary>
    public int Times { get; private set; }

    private void OnLayoutChanged(object? sender, TextViewLayoutChangedEventArgs e)
    {
        Times++;
        _other.Area.TextView.Redraw();
        _ = _other.TextViewLines.Count;
    }
}
