using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;

namespace WpfStudio.App.Features.Output;

/// <summary>
/// Shows an <see cref="OutputLog"/>. It follows the last line until the reader scrolls up, colours errors and warnings, finds with
/// Ctrl+F, and opens the place a line names on a double click.
/// </summary>
public sealed class OutputTextView : TextEditor
{
    public static readonly DependencyProperty LogProperty = DependencyProperty.Register(nameof(Log), typeof(OutputLog), typeof(OutputTextView), new PropertyMetadata(null, LogChanged));
    /// <summary>Runs with the <see cref="OutputLocation"/> of the line that is double-clicked.</summary>
    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(nameof(OpenCommand), typeof(ICommand), typeof(OutputTextView), new PropertyMetadata(null));
    private readonly SearchPanel _search;

    public OutputTextView()
    {
        IsReadOnly = true;
        ShowLineNumbers = false;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Document.UndoStack.SizeLimit = 0;
        TextArea.SetResourceReference(TextArea.SelectionBrushProperty, "EditorSelectionBrush");
        TextArea.SelectionBorder = null;
        TextArea.SelectionForeground = null;
        TextArea.SelectionCornerRadius = 2;
        TextArea.TextView.LineTransformers.Add(new SeverityColorizer(this));
        TextArea.TextView.MouseHover += (_, args) => TextArea.TextView.ToolTip = LocationAt(args) is { } location ? $"Double-click to open {location.Path}:{location.Line}" : null;
        TextArea.TextView.MouseHoverStopped += (_, _) => TextArea.TextView.ToolTip = null;
        _search = Controls.Editor.EditorFind.Install(TextArea);
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => Find()));
    }

    public OutputLog? Log
    {
        get => (OutputLog?)GetValue(LogProperty);
        set => SetValue(LogProperty, value);
    }

    public ICommand? OpenCommand
    {
        get => (ICommand?)GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    /// <summary>Opens the find box, for the text that is selected if any is.</summary>
    public void Find()
    {
        _search.Open();
        if (SelectionLength > 0 && !SelectedText.Contains('\n')) _search.SearchPattern = SelectedText;
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, _search.Reactivate);
    }

    protected override void OnPreviewMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDoubleClick(e);
        if (e.ChangedButton != MouseButton.Left || LocationAt(e) is not { } location || OpenCommand is not { } command || !command.CanExecute(location)) return;
        e.Handled = true;
        command.Execute(location);
    }

    private OutputLocation? LocationAt(MouseEventArgs args) =>
        GetPositionFromPoint(args.GetPosition(this)) is { } position ? OutputLocation.Find(Document.GetText(Document.GetLineByNumber(position.Line))) : null;

    private static void LogChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var view = (OutputTextView)target;
        if (args.OldValue is OutputLog old)
        {
            old.Appended -= view.Append;
            old.Replaced -= view.Replace;
        }
        if (args.NewValue is not OutputLog log) return;
        // Both live as long as the shell, so the view keeps up while another tab hides it.
        log.Appended += view.Append;
        log.Replaced += view.Replace;
        view.Replace();
    }

    private void Append(string text)
    {
        var follows = FollowsEnd;
        Document.Insert(Document.TextLength, text);
        if (follows)
        {
            ScrollToLastLine();
        }
    }

    private void Replace()
    {
        Document.Text = Log?.Text ?? "";
        ScrollToLastLine();
    }

    /// <summary>
    /// As <see cref="TextEditor.ScrollToEnd"/>, which scrolls to infinity. The view stops at its last page only when it is next
    /// measured, and until then the scroll bar is given infinity as its value and refuses it.
    /// </summary>
    private void ScrollToLastLine()
    {
        ScrollToHorizontalOffset(0);
        ScrollToVerticalOffset(TextArea.TextView.DocumentHeight);
    }

    private bool FollowsEnd => VerticalOffset + ViewportHeight >= ExtentHeight - 2 * TextArea.TextView.DefaultLineHeight;

    /// <summary>Errors, warnings and the places they name stand out from the rest.</summary>
    private sealed class SeverityColorizer(FrameworkElement resources) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length is 0 or > 4000) return;
            var text = CurrentContext.Document.GetText(line);
            var brush = BrushFor(text);
            if (brush is not null) ChangeLinePart(line.Offset, line.EndOffset, element => element.TextRunProperties.SetForegroundBrush(brush));
            if (OutputLocation.Find(text) is not { } location) return;
            ChangeLinePart(line.Offset + location.Start, line.Offset + location.Start + location.Length, element => element.TextRunProperties.SetTextDecorations(TextDecorations.Underline));
        }

        private Brush? BrushFor(string text)
        {
            var key = Says(text, "error") || text.StartsWith("Build FAILED", StringComparison.Ordinal) ? "DangerBrush"
                : Says(text, "warning") ? "WarningBrush"
                : text.StartsWith("Build succeeded", StringComparison.Ordinal) ? "SuccessBrush" : null;
            return key is null ? null : resources.TryFindResource(key) as Brush;
        }

        /// <summary>": error CS1002:" and "error:", not a word that only holds it or a count such as "0 Error(s)".</summary>
        private static bool Says(string text, string severity)
        {
            for (var at = text.IndexOf(severity, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(severity, at + 1, StringComparison.OrdinalIgnoreCase))
            {
                var end = at + severity.Length;
                var starts = at == 0 || at >= 2 && text[at - 1] == ' ' && text[at - 2] == ':';
                if (starts && end < text.Length && text[end] is ' ' or ':') return true;
            }
            return false;
        }
    }
}
