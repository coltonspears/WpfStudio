using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Refactoring;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Asks for a symbol's new name in the code itself: a box over the name, in the editor's font, holding the name as it is.
/// Enter renames, Ctrl+Enter shows every change first, and Esc or a click elsewhere leaves the name alone. The box is a popup
/// that is not part of the editor's tree, so the keys typed in it are not taken by the editor.
/// </summary>
internal sealed class RenameBox
{
    private const double Inset = 5;
    private readonly EditorSurface _owner;
    private readonly Popup _popup = new()
    {
        StaysOpen = true,
        AllowsTransparency = true,
        Placement = PlacementMode.Relative,
        PopupAnimation = PopupAnimation.None
    };
    private readonly TextBox _name = new()
    {
        BorderThickness = default,
        Padding = new Thickness(Inset - 2, 0, Inset, 0),
        MinWidth = 180,
        MaxWidth = 480,
        // The line it stands over can be higher than its text.
        VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _hint = new()
    {
        FontSize = 11,
        Margin = new Thickness(Inset, 3, Inset + 3, 4),
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 470
    };
    private TaskCompletionSource<RenameAnswer?>? _answer;
    private Window? _window;
    private int _offset;
    private string _current = "";

    public RenameBox(EditorSurface owner)
    {
        _owner = owner;
        _name.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _name.SetResourceReference(Control.BackgroundProperty, "EditorBrush");
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _hint.SetResourceReference(TextBlock.FontFamilyProperty, "UiFont");
        System.Windows.Automation.AutomationProperties.SetName(_name, "New name");
        _name.TextChanged += (_, _) => Explain();
        _name.PreviewKeyDown += OnKeyDown;
        _name.LostKeyboardFocus += OnFocusLost;

        var rule = new Border { Height = 1 }.WithResource(Border.BackgroundProperty, "BorderBrush");
        _popup.Child = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            // Room for the shadow, which the popup's window would cut off.
            Margin = new Thickness(0, 0, 8, 10),
            Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.25, Direction = 270 },
            Child = new StackPanel { Children = { _name, rule, _hint } }
        }.WithResource(Border.BackgroundProperty, "EditorBrush").WithResource(Border.BorderBrushProperty, "AccentBrush");
        _popup.PlacementTarget = owner.TextArea.TextView;
        owner.TextArea.TextView.ScrollOffsetChanged += (_, _) => Place();
        owner.SizeChanged += (_, _) => Place();
    }

    public bool IsAsking => _answer is not null;

    /// <summary>The name as it stands in the box.</summary>
    public string Text
    {
        get => _name.Text;
        set => _name.Text = value;
    }

    /// <summary>What is under the name: the keys, or why the name cannot be used.</summary>
    public string Hint => _hint.Text;

    /// <summary>Opens the box over the name at an offset. The answer is null when the name is to stay as it is.</summary>
    public Task<RenameAnswer?> AskAsync(int offset, string name)
    {
        Cancel();
        _offset = offset;
        _current = name;
        _name.FontFamily = _owner.FontFamily;
        _name.FontSize = _owner.FontSize;
        _name.FontWeight = _owner.TextArea.FontWeight;
        _name.Text = name;
        Explain();
        var answer = new TaskCompletionSource<RenameAnswer?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answer = answer;
        ObserveWindow(Window.GetWindow(_owner));
        _owner.ScrollTo(_owner.Document.GetLocation(offset).Line, _owner.Document.GetLocation(offset).Column);
        _owner.TextArea.TextView.EnsureVisualLines();
        Place();
        // Once the popup has its window: until then nothing in it can take the keyboard.
        _ = _owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, TakeFocus);
        return answer.Task;
    }

    /// <summary>Answers with the name in the box, unless it cannot be a name.</summary>
    public void Accept(bool review)
    {
        if (Problem(_name.Text) is not null) return;
        Close(new RenameAnswer(_name.Text, review));
    }

    public void Cancel() => Close(null);

    private void Close(RenameAnswer? answer)
    {
        if (_answer is not { } asked) return;
        _answer = null;
        bool hadFocus = _name.IsKeyboardFocusWithin;
        ObserveWindow(null);
        _popup.IsOpen = false;
        if (hadFocus) _owner.TextArea.Focus();
        asked.SetResult(answer);
    }

    private void TakeFocus()
    {
        if (!IsAsking || !_popup.IsOpen) return;
        _name.Focus();
        _name.SelectAll();
    }

    /// <summary>Over the name, with its first letter where it is in the code: a line can have a row of references above its text. The box closes when the name is scrolled out of view.</summary>
    private void Place()
    {
        if (!IsAsking) return;
        var view = _owner.TextArea.TextView;
        var position = new TextViewPosition(_owner.Document.GetLocation(Math.Min(_offset, _owner.Document.TextLength)));
        var top = view.GetVisualPosition(position, VisualYPosition.TextTop) - view.ScrollOffset;
        if (top.Y < -1 || top.Y > view.ActualHeight - view.DefaultLineHeight / 2 || top.X < -1)
        {
            Cancel();
            return;
        }
        _name.MinHeight = view.DefaultLineHeight;
        _popup.HorizontalOffset = top.X - Inset - 1;
        // Nudging the offset makes the popup measure its place again, which it does not do when only the window moved.
        _popup.VerticalOffset = top.Y - 0.5;
        _popup.VerticalOffset = top.Y - 1;
        _popup.IsOpen = true;
    }

    private void Explain()
    {
        string? problem = Problem(_name.Text);
        _hint.Text = problem ?? "Enter to rename · Ctrl+Enter to see the changes first · Esc";
        _hint.SetResourceReference(TextBlock.ForegroundProperty, problem is null ? "MutedBrush" : "WarningBrush");
    }

    /// <summary>Why a name cannot be used, or null. The name as it is now is always accepted, and renames nothing.</summary>
    private string? Problem(string name) =>
        name == _current ? null
        : name.Length == 0 ? "Type a name."
        : !SignatureText.IsIdentifier(name) ? "Use letters, digits and underscores, and do not start with a digit."
        : null;

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                Accept(review: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
                break;
            case Key.Escape:
                e.Handled = true;
                Cancel();
                break;
            case Key.Tab:
                // There is nowhere else to go in the box.
                e.Handled = true;
                break;
        }
    }

    private void OnFocusLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Another window in front takes the keyboard for a while, and the box's own menu does; anything else is a click elsewhere.
        if (e.NewFocus is null or ContextMenu or MenuItem) return;
        Cancel();
    }

    private void ObserveWindow(Window? window)
    {
        if (ReferenceEquals(window, _window)) return;
        if (_window is not null)
        {
            _window.LocationChanged -= WindowMoved;
            _window.Deactivated -= WindowDeactivated;
            _window.Activated -= WindowActivated;
        }
        _window = window;
        if (window is null) return;
        window.LocationChanged += WindowMoved;
        window.Deactivated += WindowDeactivated;
        window.Activated += WindowActivated;
    }

    private void WindowMoved(object? sender, EventArgs e) => Place();

    // A popup would float over the other application.
    private void WindowDeactivated(object? sender, EventArgs e)
    {
        // Clicking into the box itself can deactivate the window too, so this looks once the keyboard has settled.
        _ = _owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (_window?.IsActive == false && !_name.IsKeyboardFocusWithin) _popup.IsOpen = false; });
    }

    private void WindowActivated(object? sender, EventArgs e)
    {
        Place();
        _ = _owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, TakeFocus);
    }
}
