using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.App.Features.Keymap;

/// <summary>
/// Holds the Keyboard shortcuts page and makes it only when it is first measured. A collapsed element is never
/// measured, so nothing of the page, and no keymap row, is built until the settings page is first shown.
/// </summary>
public sealed class KeyboardShortcutsHost : Decorator
{
    protected override Size MeasureOverride(Size constraint)
    {
        Child ??= new KeyboardShortcutsPage();
        return base.MeasureOverride(constraint);
    }
}
