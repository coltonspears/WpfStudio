using System.Reflection;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Controls;
using WpfStudio.Contracts;
using WpfStudio.Core.Keymap;

namespace WpfStudio.App.Features.Keymap;

/// <summary>
/// Applies the keymap to a window at run time. The window's own key bindings, as its markup declares them, are the
/// defaults: each one's command id is the binding path of its command, with the parameter after a colon. Changing a
/// shortcut changes the gesture of that key binding, removes it or adds a copy; one-key shortcuts for commands the
/// markup does not bind get a key binding of their own; two-key shortcuts go to <see cref="KeyChords"/>. The markup is
/// never rewritten, so key bindings other changes add to it are picked up as defaults.
/// </summary>
public sealed class WindowKeymap
{
    private sealed record Original(KeyBinding Binding, string Id, Shortcut Shortcut, object? Parameter);

    private static readonly DependencyProperty KeymapProperty = DependencyProperty.RegisterAttached("Keymap", typeof(WindowKeymap), typeof(WindowKeymap), new PropertyMetadata(null));

    private readonly Window _window;
    private readonly List<Original> _originals = [];
    private readonly List<InputBinding> _added = [];
    private readonly KeyChordState _chords = new();
    private KeymapService? _service;
    private bool _started;

    private WindowKeymap(Window window) => _window = window;

    /// <summary>Connects the window to the keymap. The work waits for the window to load, so it adds nothing to showing it.</summary>
    public static void Attach(Window window, KeymapService service)
    {
        if (window.GetValue(KeymapProperty) is not WindowKeymap keymap)
        {
            keymap = new WindowKeymap(window);
            window.SetValue(KeymapProperty, keymap);
        }
        keymap.Connect(service);
    }

    private void Connect(KeymapService service)
    {
        if (ReferenceEquals(service, _service)) return;
        if (_service is not null) _service.Changed -= Apply;
        _service = service;
        service.Changed += Apply;
        if (_window.IsLoaded) Start();
        else
        {
            _window.Loaded -= OnLoaded;
            _window.Loaded += OnLoaded;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _window.Loaded -= OnLoaded;
        Start();
    }

    private void Start()
    {
        if (_service is not { } service) return;
        if (!_started)
        {
            _started = true;
            Snapshot();
        }
        KeyChords.SetRouter(_window, new KeyChordRouter(_chords, Execute, service.ReportChord));
        service.SetDefaults(Defaults());
        service.LoadAsync().Forget(failure => service.Report("Keyboard shortcuts could not be read: " + failure.Message));
    }

    // The key bindings as the markup made them, before any change.
    private void Snapshot()
    {
        foreach (var binding in _window.InputBindings.OfType<KeyBinding>())
        {
            if (BindingOperations.GetBinding(binding, InputBinding.CommandProperty) is not { Path.Path: { Length: > 0 } path }) continue;
            if (binding.Gesture is not KeyGesture gesture || binding.CommandParameter is not (null or string)) continue;
            var stroke = new KeyStroke(gesture.Key.ToString(), (KeyModifiers)gesture.Modifiers);
            _originals.Add(new(binding, ShortcutCatalog.CommandId(path, binding.CommandParameter as string), new Shortcut(stroke), binding.CommandParameter));
        }
    }

    private List<KeyValuePair<string, IReadOnlyList<Shortcut>>> Defaults()
    {
        var defaults = _originals.GroupBy(original => original.Id, StringComparer.Ordinal)
            .Select(group => KeyValuePair.Create(group.Key, (IReadOnlyList<Shortcut>)[.. group.Select(original => original.Shortcut)])).ToList();
        if (KeyChords.GetControlKControlE(_window) is not null)
        {
            var cleanup = BindingOperations.GetBinding(_window, KeyChords.ControlKControlEProperty)?.Path.Path is { Length: > 0 } path ? path : "CleanupActiveDocumentCommand";
            defaults.Add(KeyValuePair.Create(cleanup, (IReadOnlyList<Shortcut>)[.. ShortcutCatalog.CleanupChords.Select(text => Shortcut.Parse(text)!)]));
        }
        foreach (var (id, text) in ShortcutCatalog.VisualStudioChords)
            if (ShortcutCatalog.IsEditorCommand(id) || Resolve(id).Command is not null)
                defaults.Add(KeyValuePair.Create(id, (IReadOnlyList<Shortcut>)[Shortcut.Parse(text)!]));
        return defaults;
    }

    /// <summary>Puts the map's shortcuts on the window's key bindings and chords.</summary>
    private void Apply()
    {
        if (_service is not { } service || !_started) return;
        var map = service.Map;
        foreach (var added in _added) _window.InputBindings.Remove(added);
        _added.Clear();
        var refused = new List<string>();
        foreach (var group in _originals.GroupBy(original => original.Id, StringComparer.Ordinal))
        {
            var singles = map.Current(group.Key).Where(shortcut => !shortcut.IsChord).ToList();
            var bindings = group.ToList();
            for (int index = 0; index < bindings.Count; index++)
            {
                var binding = bindings[index].Binding;
                if (index < singles.Count && Gesture(singles[index]) is { } gesture)
                {
                    binding.Gesture = gesture;
                    if (!_window.InputBindings.Contains(binding)) _window.InputBindings.Add(binding);
                }
                else
                {
                    if (index < singles.Count) refused.Add(singles[index].ToString());
                    _window.InputBindings.Remove(binding);
                }
            }
            for (int index = bindings.Count; index < singles.Count; index++)
                AddBinding(Resolve(group.Key).Command, bindings[0].Parameter, singles[index], refused);
        }
        var bound = _originals.Select(original => original.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in map.Commands.Where(id => !bound.Contains(id)))
        {
            var singles = map.Current(id).Where(shortcut => !shortcut.IsChord).ToList();
            if (singles.Count == 0) continue;
            var (command, parameter) = ShortcutCatalog.IsEditorCommand(id) ? (new EditorKeyCommand(this, id), null) : Resolve(id);
            foreach (var shortcut in singles) AddBinding(command, parameter, shortcut, refused);
        }
        _chords.SetChords(map.Bindings().Where(binding => binding.Key.IsChord));
        if (refused.Count > 0) service.Report("These shortcuts cannot be used in this window: " + string.Join(", ", refused));
    }

    private void AddBinding(ICommand? command, object? parameter, Shortcut shortcut, List<string> refused)
    {
        if (command is null) return;
        if (Gesture(shortcut) is not { } gesture)
        {
            refused.Add(shortcut.ToString());
            return;
        }
        var binding = new KeyBinding { Command = command, CommandParameter = parameter, Gesture = gesture };
        _window.InputBindings.Add(binding);
        _added.Add(binding);
    }

    // WPF refuses some gestures (a letter without Ctrl or Alt); the keymap's own rules refuse those first, a hand-edited file may not.
    private static KeyGesture? Gesture(Shortcut shortcut)
    {
        if (shortcut.IsChord || !Enum.TryParse<Key>(shortcut.First.Key, out var key)) return null;
        try
        {
            return new KeyGesture(key, (ModifierKeys)shortcut.First.Modifiers);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The command and parameter of a command id: a key binding's, or else the property at the id's path on the window's data context.</summary>
    private (ICommand? Command, object? Parameter) Resolve(string id)
    {
        // A key binding taken off the window loses its data context, and with it its command: then the path is followed.
        if (_originals.FirstOrDefault(original => original.Id == id) is { Binding.Command: { } command } original) return (command, original.Parameter);
        var (path, parameter) = ShortcutCatalog.Split(id);
        object? current = _window.DataContext;
        foreach (var name in path.Split('.'))
            current = current?.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(current);
        return (current as ICommand, parameter);
    }

    private void Execute(string id)
    {
        var name = ShortcutCatalog.Describe(id).Name;
        if (ShortcutCatalog.IsEditorCommand(id))
        {
            RunEditorCommand(id);
            return;
        }
        var (command, parameter) = Resolve(id);
        if (command is null) _service?.Report(name + " is not available in this window");
        else if (!command.CanExecute(parameter)) _service?.Report(name + " isn't available right now");
        else command.Execute(parameter);
    }

    private void RunEditorCommand(string id)
    {
        var name = ShortcutCatalog.Describe(id).Name;
        if (FocusedEditor() is not { } editor)
        {
            _service?.Report("Put the caret in a code editor to use " + name.ToLowerInvariant());
            return;
        }
        bool done = id switch
        {
            ShortcutCatalog.CommentSelection => editor.SetLineComments(comment: true),
            ShortcutCatalog.UncommentSelection => editor.SetLineComments(comment: false),
            ShortcutCatalog.ToggleLineComment => editor.ToggleComment(),
            ShortcutCatalog.ToggleOutlining => editor.ToggleFoldAtCaret(),
            _ => false,
        };
        if (!done) _service?.Report(name + " isn't available in this editor");
    }

    private static EditorSurface? FocusedEditor()
    {
        for (var current = Keyboard.FocusedElement as DependencyObject; current is not null; current = current is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (current is EditorSurface editor) return editor;
        return null;
    }

    /// <summary>A one-key shortcut the user gave to an editor command: runs it on the focused editor.</summary>
    private sealed class EditorKeyCommand(WindowKeymap owner, string id) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => owner.RunEditorCommand(id);
    }
}
