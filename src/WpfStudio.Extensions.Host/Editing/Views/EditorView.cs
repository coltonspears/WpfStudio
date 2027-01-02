using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using Microsoft.VisualStudio.Text.Projection;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Buffers;
using WpfStudio.Extensions.Host.Editing.Layers;
using WpfStudio.Extensions.Host.Editing.Popups;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// An editor of WpfStudio, as extensions know editors.
/// </summary>
internal sealed class EditorView : IWpfTextView
{
    private readonly ViewParts _parts;
    private readonly ViewLayout _layout;
    private readonly ViewCaret _caret;
    private readonly ViewSelection _selection;
    private readonly ViewScroller _scroller;
    private readonly LayerStack _layers;
    private readonly PopupStack _popups;
    private readonly Lazy<SelectionLink> _selections;
    private readonly Queue<Action> _afterLayout = [];
    private double _left;
    private bool _hasMissedDrawing;

    /// <summary>
    /// Makes the view of an editor.
    /// </summary>
    /// <param name="editor">The editor.</param>
    /// <param name="text">Its text.</param>
    /// <param name="roles">What it is used for.</param>
    /// <param name="parts">What the view needs of other parts.</param>
    public EditorView(TextEditor editor, OpenText text, ITextViewRoleSet roles, ViewParts parts)
    {
        _parts = parts;
        Editor = editor;
        Text = text;
        Roles = roles;
        BufferGraph = parts.Graphs.CreateBufferGraph(text.Buffer);
        _layout = new ViewLayout(this);
        _caret = new ViewCaret(this);
        _selection = new ViewSelection(this);
        _scroller = new ViewScroller(this);
        _layers = new LayerStack(this, parts.Layers);
        _popups = new PopupStack(this, parts.Popups);
        _selections = new Lazy<SelectionLink>(() => new SelectionLink(this, parts.Selections.CreateBroker(this)));
        Listen();
    }

    /// <inheritdoc/>
    public event EventHandler<TextViewLayoutChangedEventArgs>? LayoutChanged;

    /// <inheritdoc/>
    public event EventHandler? ViewportLeftChanged;

    /// <inheritdoc/>
    public event EventHandler? ViewportHeightChanged;

    /// <inheritdoc/>
    public event EventHandler? ViewportWidthChanged;

    /// <inheritdoc/>
    public event EventHandler<MouseHoverEventArgs>? MouseHover;

    /// <inheritdoc/>
    public event EventHandler? Closed;

    /// <inheritdoc/>
    public event EventHandler? LostAggregateFocus;

    /// <inheritdoc/>
    public event EventHandler? GotAggregateFocus;

    /// <inheritdoc/>
    public event EventHandler? MaxTextRightCoordinateChanged;

    /// <inheritdoc/>
    public event EventHandler<BackgroundBrushChangedEventArgs>? BackgroundBrushChanged;

    /// <inheritdoc/>
    public event EventHandler<ZoomLevelChangedEventArgs> ZoomLevelChanged
    {
        add
        {
            // The text grows with its font instead.
        }

        remove
        {
        }
    }

    /// <summary>
    /// The editor.
    /// </summary>
    public TextEditor Editor { get; }

    /// <summary>
    /// The part of the editor that holds the text.
    /// </summary>
    public TextArea Area => Editor.TextArea;

    /// <summary>
    /// The text of the file.
    /// </summary>
    public OpenText Text { get; }

    /// <inheritdoc/>
    public PropertyCollection Properties { get; } = new();

    /// <inheritdoc/>
    public FrameworkElement VisualElement => Area.TextView;

    /// <inheritdoc/>
    public Brush Background
    {
        get => Editor.Background;
        set
        {
            Editor.Background = value;
            BackgroundBrushChanged?.Invoke(this, new BackgroundBrushChangedEventArgs(value));
        }
    }

    /// <inheritdoc/>
    public IWpfTextViewLineCollection TextViewLines => _layout.Lines;

    /// <inheritdoc/>
    ITextViewLineCollection ITextView.TextViewLines => _layout.Lines;

    /// <inheritdoc/>
    public IFormattedLineSource FormattedLineSource => new LineSource(this);

    /// <inheritdoc/>
    public ILineTransformSource LineTransformSource => new LineSource(this);

    /// <inheritdoc/>
    public double ZoomLevel
    {
        get => 100;
        set
        {
            // The text grows with its font instead.
        }
    }

    /// <inheritdoc/>
    public bool InLayout => _layout.IsTelling;

    /// <inheritdoc/>
    public bool InOuterLayout => _layout.IsTelling;

    /// <inheritdoc/>
    public IMultiSelectionBroker MultiSelectionBroker => _selections.Value.Broker;

    /// <inheritdoc/>
    public IViewScroller ViewScroller => _scroller;

    /// <inheritdoc/>
    public ITextCaret Caret => _caret;

    /// <inheritdoc/>
    public ITextSelection Selection => _selection;

    /// <inheritdoc/>
    public ITrackingSpan? ProvisionalTextHighlight { get; set; }

    /// <inheritdoc/>
    public ITextViewRoleSet Roles { get; }

    /// <inheritdoc/>
    public ITextBuffer TextBuffer => Text.Buffer;

    /// <inheritdoc/>
    public IBufferGraph BufferGraph { get; }

    /// <inheritdoc/>
    public ITextSnapshot TextSnapshot => Text.Buffer.CurrentSnapshot;

    /// <inheritdoc/>
    public ITextSnapshot VisualSnapshot => TextSnapshot;

    /// <inheritdoc/>
    public ITextViewModel TextViewModel => Text;

    /// <inheritdoc/>
    public ITextDataModel TextDataModel => Text;

    /// <inheritdoc/>
    public double MaxTextRightCoordinate => ((IScrollInfo)Area.TextView).ExtentWidth;

    /// <inheritdoc/>
    public double ViewportLeft
    {
        get => Area.TextView.HorizontalOffset;
        set => ((IScrollInfo)Area.TextView).SetHorizontalOffset(value);
    }

    /// <inheritdoc/>
    public double ViewportTop => Area.TextView.VerticalOffset;

    /// <inheritdoc/>
    public double ViewportRight => ViewportLeft + ViewportWidth;

    /// <inheritdoc/>
    public double ViewportBottom => ViewportTop + ViewportHeight;

    /// <inheritdoc/>
    public double ViewportWidth => Area.TextView.ActualWidth;

    /// <inheritdoc/>
    public double ViewportHeight => Area.TextView.ActualHeight;

    /// <inheritdoc/>
    public double LineHeight => Area.TextView.DefaultLineHeight;

    /// <inheritdoc/>
    public bool IsClosed { get; private set; }

    /// <inheritdoc/>
    public IEditorOptions Options => _parts.Options.GetOptions(this);

    /// <inheritdoc/>
    public bool IsMouseOverViewOrAdornments => Area.IsMouseOver || _popups.IsMouseOver;

    /// <inheritdoc/>
    public bool HasAggregateFocus => Area.IsKeyboardFocusWithin || _popups.HasFocus;

    /// <summary>
    /// A position in the text that extensions see now.
    /// </summary>
    /// <param name="offset">The position in the document.</param>
    public SnapshotPoint PointAt(int offset) => new(TextSnapshot, Math.Min(offset, TextSnapshot.Length));

    /// <summary>
    /// Whether the document and the text of extensions are the same now, so that what extensions say about it can be drawn. If they
    /// aren't, everything is drawn once more as soon as they are.
    /// </summary>
    public bool TryDraw()
    {
        var isSettled = !Text.Link.IsBehind;
        _hasMissedDrawing |= !isSettled;

        return isSettled;
    }

    /// <inheritdoc/>
    public IAdornmentLayer GetAdornmentLayer(string name) => _layers.Get(name);

    /// <inheritdoc/>
    public ISpaceReservationManager GetSpaceReservationManager(string name) => _popups.Get(name);

    /// <inheritdoc/>
    public void QueueSpaceReservationStackRefresh() => _popups.Refresh();

    /// <inheritdoc/>
    public IWpfTextViewLine GetTextViewLineContainingBufferPosition(SnapshotPoint bufferPosition) => _layout.LineOf(bufferPosition);

    /// <inheritdoc/>
    ITextViewLine ITextView.GetTextViewLineContainingBufferPosition(SnapshotPoint bufferPosition) => _layout.LineOf(bufferPosition);

    /// <inheritdoc/>
    public SnapshotSpan GetTextElementSpan(SnapshotPoint point) => _layout.LineOf(point).GetTextElementSpan(point);

    /// <inheritdoc/>
    public bool TryGetTextViewLines(out ITextViewLineCollection? textViewLines)
    {
        textViewLines = IsClosed || Text.Link.IsBehind ? null : _layout.Lines;

        return textViewLines is not null;
    }

    /// <inheritdoc/>
    public bool TryGetTextViewLineContainingBufferPosition(SnapshotPoint bufferPosition, out ITextViewLine? textViewLine)
    {
        textViewLine = IsClosed || Text.Link.IsBehind ? null : _layout.LineOf(bufferPosition);

        return textViewLine is not null;
    }

    /// <inheritdoc/>
    public void DisplayTextLineContainingBufferPosition(SnapshotPoint bufferPosition, double verticalDistance, ViewRelativePosition relativeTo) =>
        _scroller.Show(bufferPosition, verticalDistance, relativeTo);

    /// <inheritdoc/>
    public void DisplayTextLineContainingBufferPosition(
        SnapshotPoint bufferPosition,
        double verticalDistance,
        ViewRelativePosition relativeTo,
        double? viewportWidthOverride,
        double? viewportHeightOverride) => _scroller.Show(bufferPosition, verticalDistance, relativeTo);

    /// <inheritdoc/>
    public void QueuePostLayoutAction(Action action)
    {
        if (InLayout)
        {
            _afterLayout.Enqueue(action);
        }
        else
        {
            action();
        }
    }

    /// <summary>
    /// Tells extensions about a new layout.
    /// </summary>
    /// <param name="change">What is new.</param>
    public void OnLayoutChanged(TextViewLayoutChangedEventArgs change)
    {
        // Adornments go with their text before extensions see the lines and add new ones.
        _layers.Follow(change);
        _parts.Guard.RaiseEvent(this, LayoutChanged, change);
        if (change.NewViewState.ViewportWidth != change.OldViewState.ViewportWidth)
        {
            _parts.Guard.RaiseEvent(this, ViewportWidthChanged);
        }

        if (change.NewViewState.ViewportHeight != change.OldViewState.ViewportHeight)
        {
            _parts.Guard.RaiseEvent(this, ViewportHeightChanged);
        }

        _parts.Guard.RaiseEvent(this, MaxTextRightCoordinateChanged);
        _popups.Refresh();
    }

    /// <summary>
    /// Does what had to wait until all extensions knew about the layout.
    /// </summary>
    public void OnLayoutTold()
    {
        while (_afterLayout.TryDequeue(out var action))
        {
            _parts.Guard.CallExtensionPoint(action);
        }
    }

    /// <inheritdoc/>
    public void Close()
    {
        if (IsClosed)
        {
            return;
        }

        IsClosed = true;
        Ignore();
        _parts.Guard.RaiseEvent(this, Closed);
        _popups.Dispose();
        _layers.Dispose();
        _layout.Dispose();
    }

    private void Listen()
    {
        Text.Buffer.PostChanged += OnTextSettled;
        Area.Caret.PositionChanged += OnCaretMoved;
        Area.SelectionChanged += OnSelectionChanged;
        Area.IsKeyboardFocusWithinChanged += OnFocusChanged;
        Area.TextView.ScrollOffsetChanged += OnScrolled;
        Area.TextView.MouseHover += OnMouseHover;
        Area.TextView.SizeChanged += OnSizeChanged;
    }

    private void Ignore()
    {
        Text.Buffer.PostChanged -= OnTextSettled;
        Area.Caret.PositionChanged -= OnCaretMoved;
        Area.SelectionChanged -= OnSelectionChanged;
        Area.IsKeyboardFocusWithinChanged -= OnFocusChanged;
        Area.TextView.ScrollOffsetChanged -= OnScrolled;
        Area.TextView.MouseHover -= OnMouseHover;
        Area.TextView.SizeChanged -= OnSizeChanged;
    }

    private void OnTextSettled(object? sender, EventArgs e)
    {
        if (_hasMissedDrawing)
        {
            _hasMissedDrawing = false;
            Area.TextView.Redraw();
        }

        _layout.Update();
        TellMoves();
    }

    private void OnCaretMoved(object? sender, EventArgs e) => TellMoves();

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (!Text.Link.IsBehind)
        {
            _selection.Tell();
        }

        TellMoves();
    }

    // While a change is under way the caret is ahead of the text that extensions know. They hear of it when that is settled.
    private void TellMoves()
    {
        if (Text.Link.IsBehind)
        {
            return;
        }

        if (_selections.IsValueCreated)
        {
            _selections.Value.Read();
        }

        _caret.Tell();
    }

    private void OnScrolled(object? sender, EventArgs e)
    {
        _layers.Scroll();
        if (_left == ViewportLeft)
        {
            // New lines follow, and with them the news of the layout.
            return;
        }

        _left = ViewportLeft;
        _parts.Guard.RaiseEvent(this, ViewportLeftChanged);
        _layout.Read();
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e) => _layout.Read();

    private void OnFocusChanged(object? sender, DependencyPropertyChangedEventArgs e) =>
        _parts.Guard.RaiseEvent(this, Area.IsKeyboardFocusWithin ? GotAggregateFocus : LostAggregateFocus);

    private void OnMouseHover(object? sender, MouseEventArgs e)
    {
        if (MouseHover is null || Area.TextView.GetPositionFloor(e.GetPosition(Area.TextView) + Area.TextView.ScrollOffset) is not { } position)
        {
            return;
        }

        var point = PointAt(Area.Document.GetOffset(position.Location));
        _parts.Guard.RaiseEvent(this, MouseHover, new MouseHoverEventArgs(this, point, BufferGraph.CreateMappingPoint(point, PointTrackingMode.Positive)));
    }
}
