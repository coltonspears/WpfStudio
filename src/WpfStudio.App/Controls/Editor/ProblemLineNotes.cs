using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// The problems of the file where they are in the text now, moved along with every edit until the next analysis answers, and the
/// message of the worst one after the end of its line for those who turn that on. As the values while debugging, a message is
/// painted beside the text and is never part of it.
/// </summary>
internal sealed class ProblemLineNotes : IBackgroundRenderer
{
    /// <summary>A message longer than this says the rest when the pointer rests on the underlined code.</summary>
    private const int LongestMessage = 200;

    private readonly EditorSurface _owner;
    private readonly ShiftingPoints<WorkspaceDiagnostic[]> _problems = new();
    private readonly Dictionary<(string Text, bool IsError), FormattedText> _formatted = [];
    private (double Size, FontFamily Font, Color Error, Color Warning, double Dpi)? _formatKey;

    public ProblemLineNotes(EditorSurface owner)
    {
        _owner = owner;
        owner.TextArea.TextView.BackgroundRenderers.Add(this);
    }

    public KnownLayer Layer => KnownLayer.Background;

    private bool IsShown => _owner.ViewModel?.Preferences?.ShowProblemsInLines == true;

    public void Set(IEnumerable<WorkspaceDiagnostic> problems)
    {
        _problems.Set(problems.Where(problem => problem.Start >= 0).GroupBy(problem => problem.Start).Select(group => (group.Key, group.ToArray())));
        _formatted.Clear();
    }

    public void Shift(int offset, int removed, int inserted) => _problems.Shift(offset, removed, inserted);

    /// <summary>Each problem that reaches into a part of the text, with where it starts now.</summary>
    public IEnumerable<(int Start, WorkspaceDiagnostic Problem)> Between(int first, int last)
    {
        for (int index = 0; index < _problems.Count && _problems[index].Position <= last; index++)
        {
            var (start, problems) = _problems[index];
            foreach (var problem in problems)
            {
                if (start + Math.Max(1, problem.Length) >= first) yield return (start, problem);
            }
        }
    }

    /// <summary>What stands after a 1-based line; null when it has no error or warning.</summary>
    internal (string Text, bool IsError)? NoteOf(int line)
    {
        if (_owner.Document is not { } document || line < 1 || line > document.LineCount) return null;
        var place = document.GetLineByNumber(line);
        WorkspaceDiagnostic? worst = null;
        int count = 0;
        for (int index = _problems.FirstAtOrAfter(place.Offset); index < _problems.Count && _problems[index].Position <= place.EndOffset; index++)
        {
            foreach (var problem in _problems[index].Value)
            {
                if (problem.Severity is not ("Error" or "Warning")) continue;
                count++;
                if (worst is null || (problem.Severity == "Error" && worst.Severity != "Error")) worst = problem;
            }
        }
        if (worst is null) return null;
        var message = worst.Message.AsSpan().Trim();
        if (message.IndexOfAny('\r', '\n') is > 0 and var end) message = message[..end];
        var text = message.Length > LongestMessage ? string.Concat(message[..LongestMessage].TrimEnd(), "…") : message.ToString();
        return (count > 1 ? $"{text}  (+{count - 1})" : text, worst.Severity == "Error");
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!IsShown || _problems.Count == 0 || !textView.VisualLinesValid) return;
        foreach (var line in textView.VisualLines)
        {
            int number = line.FirstDocumentLine.LineNumber;
            if (NoteOf(number) is not { } note) continue;
            var text = Format(textView, note);
            var end = line.GetVisualPosition(line.VisualLength, VisualYPosition.TextTop) - textView.ScrollOffset;
            // Behind the values of a stopped program, which belong to the code itself.
            var x = end.X + _owner.DebugInlineWidth(number) + textView.WideSpaceWidth * 3;
            var y = end.Y + Math.Max(0, (textView.DefaultLineHeight - text.Height) / 2);
            drawingContext.DrawText(text, new Point(x, y));
        }
    }

    /// <summary>The room a 1-based line's message takes, padding included; 0 when it shows none.</summary>
    internal double WidthAt(int line)
    {
        if (!IsShown || NoteOf(line) is not { } note) return 0;
        var textView = _owner.TextArea.TextView;
        return textView.WideSpaceWidth * 3 + Format(textView, note).WidthIncludingTrailingWhitespace;
    }

    private FormattedText Format(TextView textView, (string Text, bool IsError) note)
    {
        var error = _owner.TryFindResource("DangerBrush") as SolidColorBrush ?? Brushes.IndianRed;
        var warning = _owner.TryFindResource("WarningBrush") as SolidColorBrush ?? Brushes.Goldenrod;
        var dpi = VisualTreeHelper.GetDpi(textView).PixelsPerDip;
        var key = (_owner.FontSize, _owner.FontFamily, error.Color, warning.Color, dpi);
        if (!Equals(_formatKey, key))
        {
            _formatted.Clear();
            _formatKey = key;
        }
        if (_formatted.TryGetValue(note, out var cached)) return cached;
        var text = new FormattedText(note.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(_owner.FontFamily, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), _owner.FontSize,
            (Brush)(note.IsError ? error : warning).GetCurrentValueAsFrozen(), dpi);
        _formatted[note] = text;
        return text;
    }
}
