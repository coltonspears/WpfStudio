using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The line breaks the status bar shows for this document, and converting them. Counting reads the whole text, so it is
/// done when asked for and again only after <see cref="RefreshLineEndings"/>, which the status bar calls once typing pauses.
/// </summary>
public sealed partial class EditorViewModel
{
    private LineEndingCounts? _lineEndings;

    /// <summary>How many breaks of each kind the text held when last counted.</summary>
    public LineEndingCounts LineEndingCounts => _lineEndings ??= LineEndings.Count(State.Content);

    public LineEndingKind LineEndingKind => LineEndingCounts.Kind;

    /// <summary>CRLF, LF, CR or Mixed. A text of one line shows the break Enter inserts in it, which is the system's.</summary>
    public string LineEndingLabel => LineEndingKind == LineEndingKind.None ? (Environment.NewLine == "\r\n" ? "CRLF" : "LF") : LineEndings.Label(LineEndingKind);

    public string LineEndingToolTip => LineEndingKind switch
    {
        LineEndingKind.None => "This file has no line breaks yet. Click to choose the line endings for it.",
        LineEndingKind.Mixed => $"This file mixes line endings: {Describe(LineEndingCounts)}. Click to convert them all to CRLF or LF.",
        _ => $"Every line ends with {LineEndings.Label(LineEndingKind)}. Click to convert the line endings.",
    };

    private static string Describe(LineEndingCounts counts) => string.Join(", ", new[]
    {
        counts.CrLf > 0 ? $"{counts.CrLf:N0} CRLF" : "", counts.Lf > 0 ? $"{counts.Lf:N0} LF" : "", counts.Cr > 0 ? $"{counts.Cr:N0} CR" : "",
    }.Where(part => part.Length > 0));

    /// <summary>Counts the breaks again and tells the status bar; cheap to call when nothing changed.</summary>
    public void RefreshLineEndings()
    {
        var before = _lineEndings;
        _lineEndings = null;
        if (before == LineEndingCounts) return;
        OnPropertyChanged(nameof(LineEndingCounts));
        OnPropertyChanged(nameof(LineEndingKind));
        OnPropertyChanged(nameof(LineEndingLabel));
        OnPropertyChanged(nameof(LineEndingToolTip));
    }

    /// <summary>
    /// Makes every line break <paramref name="newLine"/> ("\r\n" or "\n") as one undo step. Saving keeps them: a save never
    /// converts line breaks; only the Code cleanup command applies an <c>.editorconfig</c> <c>end_of_line</c>.
    /// </summary>
    [RelayCommand]
    private void ConvertLineEndings(string? newLine)
    {
        if (IsReadOnly || newLine is not ("\r\n" or "\n")) return;
        var edits = LineEndings.Edits(State.Content, newLine);
        if (edits.Count > 0 && ApplyReplacements?.Invoke(edits) != true) State.Content = WhitespaceCleanup.Apply(State.Content, edits);
        RefreshLineEndings();
    }
}
