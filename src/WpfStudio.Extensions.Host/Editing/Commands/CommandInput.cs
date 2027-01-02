using System.ComponentModel.Design;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Views;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Commands;

/// <summary>
/// Takes what the user does in an editor to the extensions that want to know of it, before the editor acts on it.
/// </summary>
internal sealed class CommandInput : IEditorDefaults, IDisposable
{
    private readonly EditorView _view;
    private readonly bool _hasHandlers;
    private bool _isPassing;
    private bool _isCanceled;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="parts">The parts that commands go through.</param>
    public CommandInput(EditorView view, SessionParts parts)
    {
        _view = view;
        Chain = new CommandChain(new ChainEnd(parts.Handlers.GetService(view), this, parts.Router), parts.Priority, parts.Guests.Guard);
        var hasBraces = parts.Languages.Braces.AreIn(view);
        view.Options.SetOptionValue(DefaultTextViewOptions.BraceCompletionEnabledOptionId, hasBraces);
        _hasHandlers = hasBraces || parts.Guests.HasCommandHandlers(view);
        CommandManager.AddPreviewExecutedHandler(view.Editor, OnPreviewExecuted);
        view.Editor.PreviewTextInput += OnPreviewTextInput;
        view.Editor.PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>
    /// The extensions that watch commands.
    /// </summary>
    public CommandChain Chain { get; }

    /// <summary>
    /// What the editor does itself although WPF has no command for it. Everything else is the window's to do.
    /// </summary>
    public Dictionary<CommandID, Action> Own { get; } = [];

    /// <inheritdoc/>
    public void Run(RoutedCommand command)
    {
        // AvalonEdit takes Enter only while it has the keyboard, but an extension may send it from a window of its own.
        if (command == EditingCommands.EnterParagraphBreak && !_view.Area.IsKeyboardFocused)
        {
            _view.Area.PerformTextInput("\n");

            return;
        }

        Pass(() => command.Execute(null, _view.Area));
    }

    /// <inheritdoc/>
    public void Type(char character)
    {
        var text = new TextComposition(InputManager.Current, _view.Area, character.ToString());
        var before = new TextCompositionEventArgs(Keyboard.PrimaryDevice, text) { RoutedEvent = UIElement.PreviewTextInputEvent };

        // WpfStudio's own features, such as several carets, listen to this one and may do the typing themselves.
        Pass(() => _view.Area.RaiseEvent(before));
        if (!before.Handled)
        {
            _view.Area.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, text) { RoutedEvent = UIElement.TextInputEvent });
        }
    }

    /// <inheritdoc/>
    public void Cancel() => _isCanceled = true;

    /// <inheritdoc/>
    public bool TryRun(CommandID id)
    {
        if (!Own.TryGetValue(id, out var run))
        {
            return false;
        }

        run();

        return true;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        CommandManager.RemovePreviewExecutedHandler(_view.Editor, OnPreviewExecuted);
        _view.Editor.PreviewTextInput -= OnPreviewTextInput;
        _view.Editor.PreviewKeyDown -= OnPreviewKeyDown;
    }

    private void OnPreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (ShouldTake(e) && EditorCommands.Find(e.Command) is { } command)
        {
            e.Handled = true;
            Chain.Run(command.Id, 0);
        }
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        // Enter, Tab and Backspace come as commands. Longer text, such as from an input method, goes straight to the editor.
        if (ShouldTake(e) && e.Text is [var character] && !char.IsControl(character))
        {
            e.Handled = true;
            using var argument = new TypedCharacter(character);
            Chain.Run(EditorCommands.Type, argument.Address);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && ShouldTake(e))
        {
            _isCanceled = false;
            Chain.Run(EditorCommands.Cancel, 0);
            e.Handled = !_isCanceled;
        }
    }

    // Only what is aimed at the text itself: a box to type in elsewhere in the editor keeps its keys.
    private bool ShouldTake(RoutedEventArgs e)
    {
        if (_isPassing)
        {
            _isPassing = false;

            return false;
        }

        return !e.Handled && (_hasHandlers || Chain.IsWatched) && ReferenceEquals(e.OriginalSource, _view.Area);
    }

    private void Pass(Action raise)
    {
        _isPassing = true;
        try
        {
            raise();
        }
        finally
        {
            _isPassing = false;
        }
    }
}
