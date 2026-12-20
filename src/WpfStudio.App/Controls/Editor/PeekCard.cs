using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// The Peek Definition card: a header with the definition's file and line, the code around it read-only and coloured as the editor
/// colours it, and the other definitions on the right when there are several. Enter or a double-click opens the place in its tab;
/// Esc closes the card. Built in code, as the hover card is, so that it needs no resources a template could miss.
/// </summary>
internal sealed class PeekCard : Border
{
    private const int VisibleLines = 16;
    private readonly PeekViewModel _model;
    private readonly TextBlock _header = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextEditor _code = new() { IsReadOnly = true, ShowLineNumbers = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12), Visibility = Visibility.Collapsed };
    private (PeekTarget? Selected, string? Text, string? Problem)? _shown;
    private readonly ListBox _targets = new() { Width = 230, BorderThickness = new Thickness(1, 0, 0, 0), Background = Brushes.Transparent };

    public PeekCard(TextEditor owner, PeekViewModel model, double width)
    {
        _model = model;
        Width = Math.Max(320, width);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);
        Margin = new Thickness(0, 2, 8, 10);
        Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.28, Direction = 270 };
        this.WithResource(BackgroundProperty, "EditorBrush").WithResource(BorderBrushProperty, "AccentBrush");

        var close = new Button { ToolTip = "Close (Esc)", Width = 22, Height = 22, Focusable = false };
        Ui.SetIcon(close, "Close");
        close.SetResourceReference(StyleProperty, "IconButton");
        close.Click += (_, _) => _model.Close();
        var open = new Button { Content = "Open", ToolTip = "Open this place in its tab (Enter)", Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 1, 8, 1), Focusable = false };
        open.Click += (_, _) => _model.OpenCommand.Execute(null);
        var header = new DockPanel { Margin = new Thickness(10, 4, 4, 4) };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(open, Dock.Right);
        header.Children.Add(close);
        if (model.Info is null) header.Children.Add(open);
        _header.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        header.Children.Add(_header);
        var rule = new Border { Height = 1 }.WithResource(BackgroundProperty, "BorderBrush");

        var body = new DockPanel();
        if (model.Info is { } info)
        {
            // Declared in an assembly: its signature and documentation, as hovering it shows them.
            body.Children.Add(new ScrollViewer { Content = new HoverCard(owner).Build(new HoverParts(info, null, null, [])), Padding = new Thickness(12, 8, 12, 10), MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }
        else
        {
            if (model.HasSeveral)
            {
                _targets.SetResourceReference(BorderBrushProperty, "BorderBrush");
                _targets.ItemsSource = model.Targets;
                _targets.DisplayMemberPath = nameof(PeekTarget.Title);
                _targets.SelectedItem = model.Selected;
                _targets.SelectionChanged += (_, _) =>
                {
                    if (_targets.SelectedItem is PeekTarget target) _model.Selected = target;
                };
                _targets.MouseDoubleClick += (_, _) => _model.OpenCommand.Execute(null);
                DockPanel.SetDock(_targets, Dock.Right);
                body.Children.Add(_targets);
            }
            _code.FontFamily = owner.FontFamily;
            _code.FontSize = owner.FontSize;
            _code.Height = Math.Ceiling(owner.TextArea.TextView.DefaultLineHeight * VisibleLines + 12);
            _code.Options.EnableHyperlinks = false;
            _code.Options.EnableEmailHyperlinks = false;
            _code.SetResourceReference(Control.BackgroundProperty, "EditorBrush");
            _code.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            _code.SetResourceReference(TextEditor.LineNumbersForegroundProperty, "GutterTextBrush");
            _code.TextArea.SetResourceReference(ICSharpCode.AvalonEdit.Editing.TextArea.SelectionBrushProperty, "EditorSelectionBrush");
            _code.MouseDoubleClick += (_, _) => _model.OpenCommand.Execute(null);
            _problem.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            body.Children.Add(_problem);
            body.Children.Add(_code);
        }
        var layout = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(rule, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(rule);
        layout.Children.Add(body);
        Child = layout;

        PreviewKeyDown += OnKeyDown;
        // The popup unloads the card each time it closes, as when its line scrolls out of view, and loads it again when it reopens:
        // listen while loaded, and catch up on what changed meanwhile.
        Loaded += (_, _) =>
        {
            model.PropertyChanged -= ModelChanged;
            model.PropertyChanged += ModelChanged;
            Show();
        };
        Unloaded += (_, _) => model.PropertyChanged -= ModelChanged;
        Show();
    }

    /// <summary>Puts the keyboard in the card, so that Esc, Enter and the arrow keys act on it.</summary>
    public void FocusContent()
    {
        if (_model.Info is null) _code.TextArea.Focus(); else Focus();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _model.Close();
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && _model.Info is null)
        {
            e.Handled = true;
            _model.OpenCommand.Execute(null);
        }
        else if ((e.Key == Key.System ? e.SystemKey : e.Key) is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.Alt && _model.HasSeveral)
        {
            // Alt+Up and Alt+Down step through the definitions while the code keeps the plain arrows.
            e.Handled = true;
            int index = Math.Clamp(_targets.SelectedIndex + (e.SystemKey == Key.Up ? -1 : 1), 0, _model.Targets.Count - 1);
            _targets.SelectedIndex = index;
        }
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(PeekViewModel.Text) or nameof(PeekViewModel.Problem) or nameof(PeekViewModel.Selected)) Show();
    }

    private void Show()
    {
        // Shown again unchanged, the card keeps where its code was scrolled.
        if (_shown is { } shown && shown == (_model.Selected, _model.Text, _model.Problem)) return;
        _shown = (_model.Selected, _model.Text, _model.Problem);
        _header.Text = _model.Info is null ? _model.Header : _model.Symbol + "  ·  no source in this workspace";
        if (_model.Info is not null) return;
        if (_model.Problem is { } problem)
        {
            _problem.Text = problem;
            _problem.Visibility = Visibility.Visible;
            _code.Visibility = Visibility.Collapsed;
            return;
        }
        _problem.Visibility = Visibility.Collapsed;
        _code.Visibility = Visibility.Visible;
        if (_model.Text is not { } text || _model.Selected is not { } target)
        {
            _code.Document = new TextDocument();
            return;
        }
        _code.SyntaxHighlighting = SyntaxHighlightingSelector.For(target.Path);
        _code.Document = new TextDocument(text);
        // The definition's line is near the top, with a little of what is above it.
        int line = Math.Clamp(target.Line, 1, _code.Document.LineCount);
        var place = _code.Document.GetLineByNumber(line);
        int offset = Math.Min(place.Offset + Math.Max(0, target.Column - 1), place.EndOffset);
        _code.TextArea.Caret.Offset = offset;
        int end = offset;
        while (end < place.EndOffset && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) end++;
        _code.Select(offset, end - offset);
        // Once the card is laid out: before that the code has no height to scroll in.
        var document = _code.Document;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (ReferenceEquals(_code.Document, document)) _code.ScrollToVerticalOffset(Math.Max(0, (line - 3) * _code.TextArea.TextView.DefaultLineHeight));
        });
    }
}
