using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.App.Controls;

/// <summary>
/// The strip above the editor that says where the caret is: in C#, the type and the member it is in, each a list to go elsewhere;
/// in XAML, the path of elements from the root to the caret's, each selecting its start tag and listing its children. It also
/// hosts the Peek Definition card of the editor below it, and reports the editor's scroll position to its document.
/// Built in code, as the marker bar is, so that a pooled document view only swaps the model it shows.
/// </summary>
public sealed class EditorNavigationBar : Border
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(EditorSurface), typeof(EditorNavigationBar), new PropertyMetadata(null, EditorChanged));
    private const int MostShown = 400, DeepestShown = 6;
    private readonly DockPanel _csharp = new();
    private readonly Button _typeButton, _memberButton;
    private readonly StackPanel _path = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
    private readonly Popup _list = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.None };
    private readonly TextBox _filter = new() { BorderThickness = new Thickness(0), Padding = new Thickness(4, 3, 4, 3), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ToggleButton _byName = new() { Content = "A–Z", ToolTip = "Sort by name instead of by position", Focusable = false, Height = 24 };
    private readonly ListBox _choices = new() { MaxHeight = 380, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly Popup _peek = new() { StaysOpen = true, AllowsTransparency = true, Placement = PlacementMode.Relative, PopupAnimation = PopupAnimation.None };
    private IReadOnlyList<NavigationChoice> _all = [];
    private CancellationTokenSource? _listing;
    private EditorViewModel? _model;
    private EditorPreferences? _preferences;
    private EditorSurface? _observed;
    private Window? _window;
    private PeekCard? _card;
    // Whether the model follows the caret for this bar: only while the bar is shown, so a hidden bar costs nothing.
    private bool _following;

    public EditorNavigationBar()
    {
        Height = 26;
        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(6, 0, 6, 0);
        SetResourceReference(BorderBrushProperty, "BorderBrush");
        AutomationProperties.SetName(this, "Navigation bar");

        _typeButton = BarButton("Types in this file");
        _memberButton = BarButton("Members of this type (Alt+M)");
        _typeButton.Click += (_, _) => OpenTypes();
        _memberButton.Click += (_, _) => OpenMembersAsync().Forget(Report);
        _typeButton.MaxWidth = 320;
        DockPanel.SetDock(_typeButton, Dock.Left);
        _csharp.Children.Add(_typeButton);
        _memberButton.HorizontalAlignment = HorizontalAlignment.Left;
        _csharp.Children.Add(_memberButton);

        var host = new Grid();
        host.Children.Add(_csharp);
        host.Children.Add(_path);
        Child = host;

        // The list: a filter over the entries, and for members a switch between position and name order.
        _byName.SetResourceReference(StyleProperty, "ToolbarToggle");
        _byName.Click += (_, _) =>
        {
            if (_model is { } model)
            {
                model.MembersByName = _byName.IsChecked == true;
                OpenMembersAsync().Forget(Report);
            }
        };
        Ui.SetPlaceholder(_filter, "Filter");
        _filter.SetResourceReference(Control.BackgroundProperty, "RaisedBrush");
        _filter.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _filter.TextChanged += (_, _) => Filter();
        _filter.PreviewKeyDown += FilterKeyDown;
        _choices.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _choices.PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (ItemUnder(args.OriginalSource) is { } choice) Choose(choice);
        };
        _choices.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter && _choices.SelectedItem is ListBoxItem { Tag: NavigationChoice choice })
            {
                args.Handled = true;
                Choose(choice);
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                CloseList();
            }
        };
        var top = new DockPanel { Margin = new Thickness(4) };
        DockPanel.SetDock(_byName, Dock.Right);
        top.Children.Add(_byName);
        top.Children.Add(_filter);
        var rule = new Border { Height = 1 }.WithResource(BackgroundProperty, "BorderBrush");
        var layout = new DockPanel { Width = 380 };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(rule, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(rule);
        layout.Children.Add(_choices);
        var chrome = new Border
        {
            Child = layout, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 2, 8, 8),
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.28, Direction = 270 }
        }.WithResource(BackgroundProperty, "RaisedBrush").WithResource(BorderBrushProperty, "StrongBorderBrush");
        _list.Child = chrome;
        _list.Closed += (_, _) =>
        {
            _listing?.Cancel();
        };

        DataContextChanged += (_, _) => Observe();
        Loaded += (_, _) =>
        {
            Observe();
            ObserveEditor(Editor);
            ObserveWindow(Window.GetWindow(this));
        };
        Unloaded += (_, _) =>
        {
            Release();
            ObserveEditor(null);
            ObserveWindow(null);
        };
    }

    public EditorSurface? Editor
    {
        get => (EditorSurface?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private static void EditorChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is EditorNavigationBar { IsLoaded: true } bar) bar.ObserveEditor(bar.Editor);
    }

    // ------------------------------------------------------------------ Model
    private void Observe()
    {
        var model = IsLoaded ? DataContext as EditorViewModel : null;
        if (ReferenceEquals(model, _model)) return;
        Release();
        _model = model;
        if (model is null) return;
        model.PropertyChanged += ModelChanged;
        model.MemberListRequested += OpenMemberList;
        _preferences = model.Preferences;
        if (_preferences is not null) _preferences.PropertyChanged += PreferenceChanged;
        if (model.PendingScroll is { } scroll && Editor is { } editor)
        {
            // A reopened tab returns to where it was scrolled, once the editor has shown its caret.
            model.PendingScroll = null;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (ReferenceEquals(editor.ViewModel, model)) editor.ScrollToVerticalOffset(scroll);
            });
        }
        Refresh();
        ShowPeek();
    }

    private void Release()
    {
        CloseList();
        HidePeek();
        if (_model is { } model)
        {
            model.PropertyChanged -= ModelChanged;
            model.MemberListRequested -= OpenMemberList;
            if (_following) model.DetachNavigation();
            // The card belongs to the editor it opened in; another tab or a closed one takes it away.
            model.Peek = null;
        }
        if (_preferences is not null) _preferences.PropertyChanged -= PreferenceChanged;
        (_model, _preferences, _following) = (null, null, false);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(EditorViewModel.NavigationTypes) or nameof(EditorViewModel.NavigationTypeAtCaret) or nameof(EditorViewModel.NavigationMemberAtCaret) or nameof(EditorViewModel.ElementPath):
                Refresh();
                break;
            case nameof(EditorViewModel.Peek):
                ShowPeek();
                break;
        }
    }

    private void PreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(EditorPreferences.ShowNavigationBar)) Refresh();
    }

    private bool IsShown => _model is { HasNavigationBar: true } && _preferences?.ShowNavigationBar != false;

    private void Refresh()
    {
        Visibility = IsShown ? Visibility.Visible : Visibility.Collapsed;
        if (_model is { } followed && IsShown != _following)
        {
            _following = IsShown;
            if (_following) followed.AttachNavigation(); else followed.DetachNavigation();
        }
        if (_model is not { } model || !IsShown) return;
        _csharp.Visibility = model.IsCSharp ? Visibility.Visible : Visibility.Collapsed;
        _path.Visibility = model.IsXaml ? Visibility.Visible : Visibility.Collapsed;
        if (model.IsCSharp)
        {
            var type = model.NavigationTypeAtCaret;
            SetContent(_typeButton, type is null ? "SymbolOther" : EditorViewModel.GlyphFor(type.Kind), type?.FullName ?? (model.NavigationTypes.Count == 0 ? "No types" : "Types"), muted: type is null);
            var member = model.NavigationMemberAtCaret;
            SetContent(_memberButton, member is null ? "SymbolOther" : EditorViewModel.GlyphFor(member.Kind), member is null ? "Members" : Signature(member), muted: member is null);
            _memberButton.IsEnabled = type is not null;
        }
        else BuildPath(model.ElementPath);
    }

    private static string Signature(NavigationMember member) => member.Type is { Length: > 0 } type && member.Kind is not ("Constructor" or "Enum member") ? $"{member.Name} : {type}" : member.Name;

    private void BuildPath(XamlElementPath path)
    {
        _path.Children.Clear();
        // A path from the last text that could be read stays, faded, while the markup is broken.
        _path.Opacity = path.IsStale ? 0.5 : 1;
        _path.ToolTip = path.IsStale ? "The markup cannot be read here; this is where the caret was in the last text that could be" : null;
        if (path.Segments.Count == 0)
        {
            _path.Children.Add(new TextBlock { Text = "No element at the caret", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) }.WithResource(TextBlock.ForegroundProperty, "SubtleBrush"));
            return;
        }
        // A deep path keeps the elements nearest the caret; the outer ones are named in the tooltip of the ellipsis before them.
        int first = Math.Max(0, path.Segments.Count - DeepestShown);
        if (first > 0)
            _path.Children.Add(new TextBlock { Text = "…", Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = string.Join(" › ", path.Segments.Take(first).Select(segment => segment.Element.Display)) }.WithResource(TextBlock.ForegroundProperty, "SubtleBrush"));
        for (int i = first; i < path.Segments.Count; i++)
        {
            var segment = path.Segments[i];
            var element = BarButton("Select this element's start tag");
            SetContent(element, i == 0 ? "Markup" : null, segment.Element.Display, muted: false, chevron: false);
            element.Click += (_, _) =>
            {
                if (_model is { } model)
                {
                    model.SelectElement(segment.Element);
                    Editor?.Focus();
                }
            };
            _path.Children.Add(element);
            var children = BarButton(segment.Children.Count == 0 ? "No elements inside" : "Elements inside");
            children.Width = 18;
            children.Padding = new Thickness(0);
            children.Content = new Glyph { Kind = "ChevronRight", Width = 10, Height = 10 };
            children.IsEnabled = segment.Children.Count > 0;
            children.Click += (_, _) => OpenChildren(children, segment);
            _path.Children.Add(children);
        }
    }

    // ------------------------------------------------------------------ Lists
    private void OpenTypes()
    {
        if (_model is not { } model) return;
        OpenList(_typeButton, model.TypeChoices(), sortable: false);
    }

    private void OpenMemberList()
    {
        if (_model is not { } model) return;
        if (model.IsXaml)
        {
            // In XAML the member list is the innermost element's children.
            if (model.ElementPath.Segments.Count > 0 && _path.Children.Count >= 2 && _path.Children[^1] is Button last)
                OpenChildren(last, model.ElementPath.Segments[^1]);
            return;
        }
        OpenMembersAsync().Forget(Report);
    }

    private async Task OpenMembersAsync()
    {
        if (_model is not { } model || model.NavigationTypeAtCaret is null) return;
        _listing?.Cancel();
        _listing = new();
        var token = _listing.Token;
        // This file's members show at once; those declared elsewhere are added when the worker has them.
        OpenList(_memberButton, model.OwnMemberChoices(), sortable: true, loading: true);
        var choices = await model.MemberChoicesAsync(token);
        if (token.IsCancellationRequested || !ReferenceEquals(model, _model)) return;
        OpenList(_memberButton, choices, sortable: true, keepFilter: true);
    }

    private void OpenChildren(Button anchor, XamlPathSegment segment) => OpenList(anchor, EditorViewModel.ChildChoices(segment), sortable: false);

    private void OpenList(UIElement anchor, IReadOnlyList<NavigationChoice> choices, bool sortable, bool loading = false, bool keepFilter = false)
    {
        _all = choices;
        _byName.Visibility = sortable ? Visibility.Visible : Visibility.Collapsed;
        _byName.IsChecked = _model?.MembersByName == true;
        if (!keepFilter) _filter.Text = "";
        _choices.Tag = loading ? "Reading the members…" : null;
        Filter();
        _list.PlacementTarget = anchor;
        if (!_list.IsOpen) _list.IsOpen = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_list.IsOpen) Keyboard.Focus(_filter);
        });
    }

    private void Filter()
    {
        string query = _filter.Text.Trim();
        _choices.Items.Clear();
        IEnumerable<NavigationChoice> shown = _all;
        if (query.Length > 0)
            shown = _all.Where(choice => !choice.IsSeparator)
                .Select(choice => (choice, score: CommandPaletteViewModel.FuzzyScore(choice.Text, query)))
                .Where(pair => pair.score is not null)
                .OrderBy(pair => pair.choice.IsDimmed).ThenByDescending(pair => pair.score)
                .Select(pair => pair.choice);
        ListBoxItem? current = null;
        foreach (var choice in shown.Take(MostShown))
        {
            var item = Row(choice);
            _choices.Items.Add(item);
            if (choice.IsCurrent && query.Length == 0) current = item; // With a filter, the best match comes first.
        }
        if (_choices.Items.Count == 0)
            _choices.Items.Add(new ListBoxItem { IsEnabled = false, Content = _choices.Tag as string ?? (query.Length > 0 ? "Nothing matches" : "Nothing here") });
        var first = current ?? _choices.Items.OfType<ListBoxItem>().FirstOrDefault(item => item.Tag is NavigationChoice { IsSeparator: false });
        _choices.SelectedItem = first;
        if (first is not null) _choices.ScrollIntoView(first);
    }

    private static ListBoxItem Row(NavigationChoice choice)
    {
        if (choice.IsSeparator)
        {
            var label = new TextBlock { Text = choice.Text, FontSize = 11, Margin = new Thickness(0, 6, 0, 2) }.WithResource(TextBlock.ForegroundProperty, "SubtleBrush");
            return new ListBoxItem { Content = label, IsEnabled = false, Focusable = false, Tag = choice };
        }
        var row = new DockPanel { Margin = new Thickness(choice.Indent * 14, 1, 0, 1) };
        var glyph = new Glyph { Kind = choice.Glyph, Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(glyph, Dock.Left);
        row.Children.Add(glyph);
        if (choice.Detail is { Length: > 0 } detail)
        {
            var note = new TextBlock { Text = detail, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170, VerticalAlignment = VerticalAlignment.Center }.WithResource(TextBlock.ForegroundProperty, "SubtleBrush");
            DockPanel.SetDock(note, Dock.Right);
            row.Children.Add(note);
        }
        row.Children.Add(new TextBlock { Text = choice.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = choice.IsCurrent ? FontWeights.SemiBold : FontWeights.Normal });
        return new ListBoxItem { Content = row, Tag = choice, Opacity = choice.IsDimmed ? 0.62 : 1, ToolTip = choice.IsDimmed ? choice.Detail : null };
    }

    private void FilterKeyDown(object sender, KeyEventArgs args)
    {
        switch (args.Key)
        {
            case Key.Down or Key.Up or Key.PageDown or Key.PageUp:
                args.Handled = true;
                Move(args.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => 10, _ => -10 });
                break;
            case Key.Enter:
                args.Handled = true;
                if (_choices.SelectedItem is ListBoxItem { Tag: NavigationChoice { IsSeparator: false } choice }) Choose(choice);
                break;
            case Key.Escape:
                args.Handled = true;
                CloseList();
                break;
        }
    }

    private void Move(int step)
    {
        var rows = _choices.Items.OfType<ListBoxItem>().ToList();
        if (rows.Count == 0) return;
        int index = rows.IndexOf(_choices.SelectedItem as ListBoxItem ?? rows[0]);
        int direction = Math.Sign(step), target = Math.Clamp(index + step, 0, rows.Count - 1);
        // Separators cannot be chosen: skip past them, or back off when the list ends on one.
        while (target >= 0 && target < rows.Count && rows[target].Tag is not NavigationChoice { IsSeparator: false }) target += direction;
        if (target < 0 || target >= rows.Count) return;
        _choices.SelectedItem = rows[target];
        _choices.ScrollIntoView(rows[target]);
    }

    private static NavigationChoice? ItemUnder(object source)
    {
        for (var node = source as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ListBoxItem { Tag: NavigationChoice { IsSeparator: false } choice, IsEnabled: true }) return choice;
        return null;
    }

    private void Choose(NavigationChoice choice)
    {
        var model = _model;
        CloseList();
        Editor?.Focus();
        model?.Choose(choice);
    }

    private void CloseList()
    {
        _listing?.Cancel();
        if (!_list.IsOpen) return;
        _list.IsOpen = false;
        Editor?.Focus();
    }

    // ------------------------------------------------------------------ Peek
    private void ShowPeek()
    {
        if (_model?.Peek is not { } peek || Editor is not { } editor)
        {
            HidePeek();
            return;
        }
        if (_card is not null && ReferenceEquals(_card.Tag, peek))
        {
            PlacePeek();
            return;
        }
        HidePeek();
        _card = new PeekCard(editor, peek, editor.TextArea.TextView.ActualWidth - 16) { Tag = peek };
        _peek.Child = _card;
        _peek.PlacementTarget = editor.TextArea.TextView;
        MakeRoomForPeek(editor, peek);
        PlacePeek();
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (ReferenceEquals(_card?.Tag, peek) && _peek.IsOpen) _card.FocusContent();
        });
    }

    private void HidePeek()
    {
        if (_card is null) return;
        bool hadFocus = _card.IsKeyboardFocusWithin;
        _peek.IsOpen = false;
        _peek.Child = null;
        _card = null;
        // Closing the card puts the keyboard back where the caret was.
        if (hadFocus) Editor?.Focus();
    }

    /// <summary>Scrolls a line near the bottom up, so that the card under it fits in the editor.</summary>
    private static void MakeRoomForPeek(EditorSurface editor, PeekViewModel peek)
    {
        var view = editor.TextArea.TextView;
        var location = editor.Document.GetLocation(Math.Clamp(peek.AnchorOffset, 0, editor.Document.TextLength));
        double top = view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(location), VisualYPosition.LineTop).Y;
        double card = view.DefaultLineHeight * 18 + 60;
        if (top - view.VerticalOffset + view.DefaultLineHeight + card > view.ActualHeight) editor.ScrollToVerticalOffset(Math.Max(0, top - view.ActualHeight / 4));
    }

    /// <summary>Under the line the card was opened at, while that line is in view.</summary>
    private void PlacePeek()
    {
        if (_card is null || _model?.Peek is not { } peek || Editor is not { } editor) return;
        var view = editor.TextArea.TextView;
        int offset = Math.Clamp(peek.AnchorOffset, 0, editor.Document.TextLength);
        var location = editor.Document.GetLocation(offset);
        double bottom = view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(location), VisualYPosition.LineBottom).Y - view.VerticalOffset;
        if (bottom < 0 || bottom > view.ActualHeight - view.DefaultLineHeight)
        {
            _peek.IsOpen = false;
            return;
        }
        _peek.HorizontalOffset = 8;
        // Nudging the offset makes the popup measure its place again, which it does not do when only the window moved.
        _peek.VerticalOffset = bottom + 0.01;
        _peek.VerticalOffset = bottom;
        if (!_peek.IsOpen) _peek.IsOpen = true;
    }

    // ------------------------------------------------------------------ Editor and window
    private void ObserveEditor(EditorSurface? editor)
    {
        if (ReferenceEquals(editor, _observed)) return;
        if (_observed is { } previous) previous.TextArea.TextView.ScrollOffsetChanged -= ScrollChanged;
        _observed = editor;
        if (editor is not null) editor.TextArea.TextView.ScrollOffsetChanged += ScrollChanged;
    }

    private void ScrollChanged(object? sender, EventArgs args)
    {
        if (_observed is { } editor && _model is { } model && ReferenceEquals(editor.ViewModel, model)) model.ScrollOffset = editor.TextArea.TextView.VerticalOffset;
        PlacePeek();
    }

    private void ObserveWindow(Window? window)
    {
        if (ReferenceEquals(window, _window)) return;
        if (_window is not null)
        {
            _window.LocationChanged -= WindowMoved;
            _window.SizeChanged -= WindowMoved;
            _window.Deactivated -= WindowDeactivated;
            _window.Activated -= WindowMoved;
        }
        _window = window;
        if (window is not null)
        {
            window.LocationChanged += WindowMoved;
            window.SizeChanged += WindowMoved;
            window.Deactivated += WindowDeactivated;
            window.Activated += WindowMoved;
        }
    }

    private void WindowMoved(object? sender, EventArgs args) => PlacePeek();

    // A popup would float over other applications; the card comes back when the window does, if it is still open.
    private void WindowDeactivated(object? sender, EventArgs args)
    {
        if (_card is not null && !_card.IsKeyboardFocusWithin) _peek.IsOpen = false;
    }

    // ------------------------------------------------------------------ Pieces
    private static Button BarButton(string tip)
    {
        var button = new Button { ToolTip = tip, Height = 22, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 2, 0), Focusable = false, VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(StyleProperty, "ToolbarButton");
        return button;
    }

    private static void SetContent(Button button, string? glyph, string text, bool muted, bool chevron = true)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph is not null) row.Children.Add(new Glyph { Kind = glyph, Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (muted) label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        row.Children.Add(label);
        if (chevron) row.Children.Add(new Glyph { Kind = "ChevronDown", Width = 10, Height = 10, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        button.Content = row;
    }

    private void Report(Exception fault) => _model?.ReportFault(fault);
}
