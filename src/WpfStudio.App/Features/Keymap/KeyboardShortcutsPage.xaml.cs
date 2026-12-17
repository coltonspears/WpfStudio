using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.Core.Keymap;

namespace WpfStudio.App.Features.Keymap;

/// <summary>
/// Settings › Keyboard shortcuts. The view's part of recording: the recorder takes keyboard focus when it appears,
/// turns each key it receives into a stroke for the model, and keeps the key from reaching the window's own shortcuts.
/// </summary>
public partial class KeyboardShortcutsPage : UserControl
{
    public KeyboardShortcutsPage() => InitializeComponent();

    private KeyboardShortcutsViewModel? Model => Root.DataContext as KeyboardShortcutsViewModel;

    private void OnRecorderVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is UIElement { IsVisible: true } recorder) _ = recorder.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => recorder.Focus());
    }

    private void OnRecorderKeyDown(object sender, KeyEventArgs e)
    {
        if (Model is not { } model || (sender as FrameworkElement)?.DataContext is not KeymapRowViewModel { IsRecording: true } row) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed) return;
        // With a conflict on show, Tab reaches its buttons; only Esc is still read.
        if (row.HasCandidate && key != Key.Escape) return;
        e.Handled = true;
        model.RecordStroke(new KeyStroke(key.ToString(), (KeyModifiers)Keyboard.Modifiers), e.IsRepeat);
    }

    // Clicking elsewhere ends recording, unless a conflict waits for its Reassign or Cancel button.
    private void OnRecorderLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: KeymapRowViewModel { IsRecording: true, HasCandidate: false } } recorder || Model is not { } model) return;
        if (e.NewFocus is DependencyObject focus && recorder.IsAncestorOf(focus)) return;
        model.CancelRecording();
    }
}
