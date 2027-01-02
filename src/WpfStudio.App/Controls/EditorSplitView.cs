using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace WpfStudio.App.Controls;

/// <summary>Where a tab shows a second view of its file.</summary>
public enum SecondView { None, Below, Beside }

/// <summary>
/// An editor, and while its tab is split a second one on the same file, below it or beside it. The first stays the same element, so
/// its caret, folding and scroll place live on when the split opens or closes.
/// </summary>
[ContentProperty(nameof(First))]
public sealed class EditorSplitView : Grid
{
    private const double MinimumSide = 80;
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(EditorSurface), typeof(EditorSplitView),
        new PropertyMetadata(null, (owner, _) => ((EditorSplitView)owner).Arrange()));
    public static readonly DependencyProperty SecondViewProperty = DependencyProperty.Register(nameof(SecondView), typeof(SecondView), typeof(EditorSplitView),
        new PropertyMetadata(SecondView.None, (owner, _) => ((EditorSplitView)owner).Arrange()));
    private static readonly DependencyPropertyKey ActiveEditorKey = DependencyProperty.RegisterReadOnly(nameof(ActiveEditor), typeof(EditorSurface), typeof(EditorSplitView), new PropertyMetadata(null));
    public static readonly DependencyProperty ActiveEditorProperty = ActiveEditorKey.DependencyProperty;
    private UIElement? _first;
    private DockPanel? _second;
    private GridSplitter? _splitter;

    public EditorSplitView() => AddHandler(GotKeyboardFocusEvent, new RoutedEventHandler((_, args) =>
    {
        for (var element = args.OriginalSource as DependencyObject; element is Visual && !ReferenceEquals(element, this); element = VisualTreeHelper.GetParent(element))
            if (element is EditorSurface editor)
            {
                ActiveEditor = editor;
                return;
            }
    }), handledEventsToo: true);

    /// <summary>The editor in <see cref="First"/>.</summary>
    public EditorSurface? Editor
    {
        get => (EditorSurface?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    public SecondView SecondView
    {
        get => (SecondView)GetValue(SecondViewProperty);
        set => SetValue(SecondViewProperty, value);
    }

    /// <summary>The editor used last, which the bar with the file's types and members belongs to.</summary>
    public EditorSurface? ActiveEditor
    {
        get => (EditorSurface?)GetValue(ActiveEditorProperty);
        private set => SetValue(ActiveEditorKey, value);
    }

    /// <summary>The first editor with what sits beside it, such as the marker bar.</summary>
    public UIElement? First
    {
        get => _first;
        set
        {
            if (ReferenceEquals(_first, value)) return;
            if (_first is not null) Children.Remove(_first);
            _first = value;
            if (value is not null) Children.Insert(0, value);
        }
    }

    internal EditorSurface? Second { get; private set; }

    private void Arrange()
    {
        if (Editor is not { } editor)
        {
            ActiveEditor = null;
            return;
        }
        if (SecondView == SecondView.None)
        {
            Close(editor);
            return;
        }
        if (Second is null) Open(editor);
        bool below = SecondView == SecondView.Below;
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        if (below)
        {
            RowDefinitions.Add(new RowDefinition { MinHeight = MinimumSide });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { MinHeight = MinimumSide });
        }
        else
        {
            ColumnDefinitions.Add(new ColumnDefinition { MinWidth = MinimumSide });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { MinWidth = MinimumSide });
        }
        _splitter!.Width = below ? double.NaN : 5;
        _splitter.Height = below ? 5 : double.NaN;
        _splitter.ResizeDirection = below ? GridResizeDirection.Rows : GridResizeDirection.Columns;
        SetRow(_splitter, below ? 1 : 0);
        SetColumn(_splitter, below ? 0 : 1);
        SetRow(_second!, below ? 2 : 0);
        SetColumn(_second!, below ? 0 : 2);
    }

    private void Open(EditorSurface editor)
    {
        Second = new EditorSurface { IsSecondView = true, ContextMenu = editor.ContextMenu };
        Second.SetResourceReference(Control.BackgroundProperty, "EditorBrush");
        Second.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        Second.SetResourceReference(ICSharpCode.AvalonEdit.TextEditor.LineNumbersForegroundProperty, "GutterTextBrush");
        AutomationProperties.SetName(Second, "Second view of the file");
        var marks = new EditorMarkerBar { Editor = Second };
        DockPanel.SetDock(marks, Dock.Right);
        // What extensions put at the edges of the view goes into the panel right around it.
        _second = new DockPanel { Children = { marks, new DockPanel { Children = { Second } } } };
        _splitter = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        AutomationProperties.SetName(_splitter, "Resize the two views of the file");
        Children.Add(_splitter);
        Children.Add(_second);
        Second.SetBinding(EditorSurface.ViewModelProperty, new System.Windows.Data.Binding(nameof(EditorSurface.ViewModel)) { Source = editor });
        ActiveEditor ??= editor;
    }

    private void Close(EditorSurface editor)
    {
        if (Second is { } second)
        {
            // The view that was used last is the one to go on with.
            bool active = second.Leads;
            int caret = second.CaretOffset;
            double top = second.VerticalOffset;
            Second = null;
            Children.Remove(_second);
            Children.Remove(_splitter);
            (_second, _splitter) = (null, null);
            second.ViewModel = null;
            RowDefinitions.Clear();
            ColumnDefinitions.Clear();
            if (active)
            {
                editor.TakeLead();
                editor.CaretOffset = Math.Min(caret, editor.Document.TextLength);
                editor.ScrollToVerticalOffset(top);
                editor.Focus();
            }
        }
        ActiveEditor = editor;
    }
}
