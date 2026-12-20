using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.Api.GraphQL;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Wires the query editor to its model: GraphQL colours, the completion popup (as a name is typed, after $ and @, and on
/// Ctrl+Space), squiggles with the problem shown on hover, and the explorer's selection. The view is reused when another
/// request tab is selected, so it follows its DataContext and only the shown model is active.
/// </summary>
public partial class GraphQLBodyView : UserControl
{
    private readonly GraphQLSquiggles _squiggles;
    private GraphQLEditorViewModel? _model;
    private CompletionWindow? _completion;
    private ToolTip? _hover;
    private TextBlock? _hoverText;

    public GraphQLBodyView()
    {
        InitializeComponent();
        QueryEditor.SyntaxHighlighting = GraphQLHighlighting.Definition;
        _squiggles = new GraphQLSquiggles(this);
        var textView = QueryEditor.TextArea.TextView;
        textView.BackgroundRenderers.Add(_squiggles);
        textView.MouseHover += ShowProblem;
        textView.MouseHoverStopped += HideProblem;
        QueryEditor.TextArea.TextEntered += Typed;
        QueryEditor.PreviewKeyDown += KeyPressed;
        DataContextChanged += (_, _) => Attach();
        IsVisibleChanged += (_, _) => Attach();
        Unloaded += (_, _) =>
        {
            _completion?.Close();
            HideProblem(this, EventArgs.Empty);
            Detach();
        };
    }

    // The model of the tab shown, while this editor is visible; none otherwise.
    private void Attach()
    {
        var model = IsVisible && DataContext is ApiRequestTabViewModel { BodyEditor.HasGraphQLBody: true } tab
            ? tab.BodyEditor.GraphQL
            : null;
        if (ReferenceEquals(model, _model)) return;
        Detach();
        _model = model;
        if (model is null) return;
        model.PropertyChanged += ModelChanged;
        ShowDiagnostics();
        model.Activate();
    }

    private void Detach()
    {
        _completion?.Close();
        if (_model is null) return;
        _model.PropertyChanged -= ModelChanged;
        _model.Deactivate();
        _model = null;
        ShowDiagnostics();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GraphQLEditorViewModel.Diagnostics)) ShowDiagnostics();
    }

    private void ShowDiagnostics()
    {
        _squiggles.Diagnostics = _model?.Diagnostics ?? [];
        QueryEditor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    // ------------------------------------------------------------------ completion

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        ShowCompletion();
    }

    private void Typed(object sender, TextCompositionEventArgs e)
    {
        if (_completion is not null || _model?.Schema is null || e.Text.Length != 1) return;
        var typed = e.Text[0];
        var caret = QueryEditor.CaretOffset;
        // The first letter of a name, not every letter of it; the open list filters as the rest is typed.
        var startsName = GraphQLLexer.IsNameStart(typed) && (caret < 2 || !GraphQLLexer.IsNamePart(QueryEditor.Document.GetCharAt(caret - 2)));
        if (startsName || typed is '$' or '@') ShowCompletion();
    }

    private void ShowCompletion()
    {
        if (_model is null) return;
        var document = QueryEditor.Document;
        var caret = QueryEditor.CaretOffset;
        var result = _model.Complete(document.Text, caret);
        if (result.Items.Count == 0) return;
        _completion?.Close();
        var window = new CompletionWindow(QueryEditor.TextArea) { StartOffset = result.ReplaceStart, EndOffset = caret, CloseWhenCaretAtBeginning = false, MinWidth = 280 };
        foreach (var item in result.Items) window.CompletionList.CompletionData.Add(new GraphQLCompletionData(item));
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_completion, window)) _completion = null;
        };
        _completion = window;
        window.Show();
        if (caret > result.ReplaceStart) window.CompletionList.SelectItem(document.GetText(result.ReplaceStart, caret - result.ReplaceStart));
    }

    // ------------------------------------------------------------------ problems on hover

    private void ShowProblem(object sender, MouseEventArgs e)
    {
        if (_model is null) return;
        var position = QueryEditor.GetPositionFromPoint(e.GetPosition(QueryEditor));
        if (position is null) return;
        if (_squiggles.At(QueryEditor.Document.GetOffset(position.Value.Location)) is not { } problem) return;
        _hoverText ??= new TextBlock { TextWrapping = TextWrapping.Wrap };
        _hoverText.Text = problem.Message;
        _hover ??= new ToolTip { Placement = PlacementMode.Mouse, MaxWidth = 480, Content = _hoverText };
        _hover.PlacementTarget = QueryEditor;
        _hover.IsOpen = true;
        e.Handled = true;
    }

    private void HideProblem(object sender, EventArgs e)
    {
        if (_hover is not null) _hover.IsOpen = false;
    }

    // ------------------------------------------------------------------ explorer

    private void ExplorerSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (sender is FrameworkElement { DataContext: GraphQLExplorerViewModel explorer }) explorer.Selected = e.NewValue;
    }
}
