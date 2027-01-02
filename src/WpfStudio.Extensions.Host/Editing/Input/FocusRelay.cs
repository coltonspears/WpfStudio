using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Editing;

namespace WpfStudio.Extensions.Host.Editing.Input;

/// <summary>
/// Gives the keyboard to an editor when an extension gives it to a part of it that can't be typed into, as the element that
/// <c>VisualElement</c> returns.
/// </summary>
internal sealed class FocusRelay : IDisposable
{
    private readonly FrameworkElement _from;
    private readonly TextArea _to;

    /// <summary>
    /// Begins to pass it on.
    /// </summary>
    /// <param name="from">The part.</param>
    /// <param name="to">The part that can be typed into.</param>
    public FocusRelay(FrameworkElement from, TextArea to)
    {
        _from = from;
        _to = to;
        from.Focusable = true;
        from.FocusVisualStyle = null;
        KeyboardNavigation.SetIsTabStop(from, false);
        from.GotKeyboardFocus += OnGotKeyboardFocus;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _from.GotKeyboardFocus -= OnGotKeyboardFocus;
        _from.Focusable = false;
    }

    private void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (ReferenceEquals(e.NewFocus, _from))
        {
            _to.Focus();
        }
    }
}
