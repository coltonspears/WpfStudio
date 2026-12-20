using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using WpfStudio.App.Controls;
using WpfStudio.Core.Keymap;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Behaviors;

/// <summary>Where the two-key shortcuts of an element go: the chords it answers to, what runs a completed one, and who hears about the wait.</summary>
/// <param name="Execute">Runs the command of a completed chord, by keymap command id.</param>
/// <param name="Stepped">Told when a chord is armed, completed or cancelled, for the status bar.</param>
public sealed record KeyChordRouter(KeyChordState State, Action<string> Execute, Action<ChordStep>? Stepped = null);

/// <summary>
/// Two-key shortcuts as Visual Studio has them, which a WPF key binding cannot express: Ctrl+K, Ctrl+C comments,
/// Ctrl+R, Ctrl+R renames, and so on. The first key is swallowed and waits for one more key; a key that finishes no
/// chord ends the wait and is handled as usual, so Ctrl+E alone still opens recent files. The keymap gives the window a
/// <see cref="KeyChordRouter"/> with every chord; until then <see cref="ControlKControlEProperty"/> alone answers
/// Ctrl+K, then Ctrl+E (or E). In a text box, the terminal or a text view other than a code editor no chord starts,
/// so their keys keep their own meaning (Ctrl+K deletes to the end of the line in a shell, Ctrl+R searches history).
/// </summary>
public static class KeyChords
{
    public static readonly DependencyProperty ControlKControlEProperty = DependencyProperty.RegisterAttached("ControlKControlE", typeof(ICommand), typeof(KeyChords), new PropertyMetadata(null, Changed));
    public static void SetControlKControlE(DependencyObject target, ICommand? value) => target.SetValue(ControlKControlEProperty, value);
    public static ICommand? GetControlKControlE(DependencyObject target) => (ICommand?)target.GetValue(ControlKControlEProperty);

    /// <summary>
    /// True on an element that reads keys itself, such as the shortcut recorder in Settings: no chord starts there and
    /// a waiting chord is forgotten, so recording Ctrl+K, Ctrl+C records it rather than running it.
    /// </summary>
    public static readonly DependencyProperty CapturesKeysProperty = DependencyProperty.RegisterAttached("CapturesKeys", typeof(bool), typeof(KeyChords), new PropertyMetadata(false));
    public static void SetCapturesKeys(DependencyObject target, bool value) => target.SetValue(CapturesKeysProperty, value);
    public static bool GetCapturesKeys(DependencyObject target) => (bool)target.GetValue(CapturesKeysProperty);

    public static readonly DependencyProperty RouterProperty = DependencyProperty.RegisterAttached("Router", typeof(KeyChordRouter), typeof(KeyChords), new PropertyMetadata(null, Changed));
    /// <summary>Gives the element its chords. Replaces the Ctrl+K, Ctrl+E router <see cref="ControlKControlEProperty"/> made.</summary>
    public static void SetRouter(UIElement element, KeyChordRouter? value) => element.SetValue(RouterProperty, value);
    public static KeyChordRouter? GetRouter(UIElement element) => (KeyChordRouter?)element.GetValue(RouterProperty);

    private static void Changed(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not UIElement element) return;
        element.PreviewKeyDown -= KeyDown;
        if (GetControlKControlE(element) is not null || GetRouter(element) is not null) element.PreviewKeyDown += KeyDown;
    }

    // Before the keymap is attached: Ctrl+K, then Ctrl+E or E runs the element's ControlKControlE command.
    private static KeyChordRouter? CleanupRouter(UIElement element)
    {
        if (GetControlKControlE(element) is null) return null;
        var state = new KeyChordState();
        state.SetChords(ShortcutCatalog.CleanupChords.Select(text => KeyValuePair.Create(Shortcut.Parse(text)!, "Cleanup")));
        var router = new KeyChordRouter(state, _ =>
        {
            if (GetControlKControlE(element) is { } command && command.CanExecute(null)) command.Execute(null);
        });
        SetRouter(element, router);
        return router;
    }

    private static void KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not UIElement element || (GetRouter(element) ?? CleanupRouter(element)) is not { } router) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Keys an input method or a dead key is composing are not keys of a shortcut.
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed) return;
        var stroke = new KeyStroke(key.ToString(), (KeyModifiers)Keyboard.Modifiers);
        // Most keys neither finish nor start a chord: they go through without a walk up the tree.
        if (router.State.Armed is null && !router.State.StartsChord(stroke)) return;
        var source = e.OriginalSource as DependencyObject;
        if (CapturesKeys(source))
        {
            router.State.Reset();
            return;
        }
        var step = router.State.Press(stroke, Environment.TickCount64, MayStartChord(source), e.IsRepeat);
        switch (step.Outcome)
        {
            case ChordOutcome.Armed:
                e.Handled = true;
                router.Stepped?.Invoke(step);
                break;
            case ChordOutcome.Completed:
                e.Handled = true;
                router.Stepped?.Invoke(step);
                router.Execute(step.CommandId!);
                break;
            case ChordOutcome.Cancelled or ChordOutcome.TimedOut:
                router.Stepped?.Invoke(step);
                break;
        }
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject? source)
    {
        for (var current = source; current is not null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            yield return current;
    }

    private static bool CapturesKeys(DependencyObject? source) => Ancestors(source).Any(GetCapturesKeys);

    // A code editor takes the chord; a text box, the terminal and other text views keep the keys for themselves.
    private static bool MayStartChord(DependencyObject? source)
    {
        foreach (var current in Ancestors(source))
        {
            if (current is EditorSurface) return true;
            if (current is TextBoxBase or PasswordBox or TextEditor or TerminalSurface) return false;
        }
        return true;
    }
}
