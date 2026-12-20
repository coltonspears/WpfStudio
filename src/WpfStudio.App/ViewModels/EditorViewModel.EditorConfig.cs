using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.EditorConfig;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// What the <c>.editorconfig</c> files above this document ask for, and the indentation the editor uses for it: the
/// Tab key, new lines and the status bar follow <see cref="Indentation"/>, not only the editor settings.
/// </summary>
public sealed partial class EditorViewModel
{
    /// <summary>The cascaded <c>.editorconfig</c> properties for this file; empty when no file applies.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Indentation), nameof(IndentationLabel), nameof(IndentationToolTip), nameof(ColumnGuide))]
    public partial EditorConfigProperties EditorConfig { get; set; } = EditorConfigProperties.Empty;

    /// <summary>Chosen from the status bar for this file while it stays open; wins over the <c>.editorconfig</c> and the settings.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Indentation), nameof(IndentationLabel), nameof(IndentationToolTip))]
    public partial EditorIndentation? IndentationOverride { get; set; }

    /// <summary>How this file is indented: the status-bar choice, else the <c>.editorconfig</c>, else the editor settings.</summary>
    public EditorIndentation Indentation => IndentationOverride
        ?? EditorIndentation.Resolve(EditorConfig, Preferences?.TabSize ?? 4, Preferences?.InsertSpaces ?? true);

    public string IndentationLabel => Indentation.Label;

    public string IndentationToolTip => IndentationOverride is not null
        ? "Indentation chosen for this file until it is closed. Click to change or convert it."
        : Indentation.Source is { } source
            ? $"Indentation set by {source}. Click to choose or convert this file's indentation."
            : "Indentation from the editor settings: no .editorconfig sets it for this file. Click to choose or convert this file's indentation.";

    /// <summary>The column the guide is drawn at when the <c>.editorconfig</c> sets <c>max_line_length</c>; null otherwise.</summary>
    public int? ColumnGuide => EditorConfig.MaxLineLength;

    /// <summary>The editor settings changed: indentation that falls back to them changes too.</summary>
    public void RefreshIndentation()
    {
        OnPropertyChanged(nameof(Indentation));
        OnPropertyChanged(nameof(IndentationLabel));
        OnPropertyChanged(nameof(IndentationToolTip));
    }

    /// <summary>The choices of the indentation dropdown in the status bar.</summary>
    public static IReadOnlyList<EditorIndentation> IndentationChoices { get; } =
        [new(2, true, null), new(4, true, null), new(8, true, null), new(4, false, null)];

    /// <summary>
    /// Re-indents the whole file to <paramref name="target"/> as one undo step, and keeps using that indentation for this
    /// file. The current indentation is judged from the text, so a file that does not match its settings converts correctly.
    /// </summary>
    [RelayCommand]
    private void ConvertIndentation(EditorIndentation? target)
    {
        if (target is null || IsReadOnly) return;
        var current = Indentation;
        var from = new EditorIndentation(current.Size, !IndentationConversion.StartsWithTabsMostly(State.Content), null);
        var edits = IndentationConversion.Edits(State.Content, from, target);
        IndentationOverride = target;
        if (edits.Count == 0) return;
        if (ApplyReplacements?.Invoke(edits) != true) State.Content = WhitespaceCleanup.Apply(State.Content, edits);
    }

    /// <summary>
    /// Applies edit batches in order as one undo step; each batch is relative to the text the batches before it leave.
    /// The editor surface sets this while it shows the document, so the caret and scroll position stay where they are.
    /// </summary>
    public Func<IReadOnlyList<IReadOnlyList<TextReplacement>>, bool>? ApplyReplacementSteps { get; set; }

    /// <summary>Applies <paramref name="steps"/> through the surface, or to the text when no surface shows this document.</summary>
    public void ApplySteps(IReadOnlyList<IReadOnlyList<TextReplacement>> steps)
    {
        if (steps.All(step => step.Count == 0)) return;
        if (ApplyReplacementSteps?.Invoke(steps) == true) return;
        var text = State.Content;
        foreach (var step in steps) text = WhitespaceCleanup.Apply(text, step);
        State.Content = text;
    }

    /// <summary>Asks the shell to run the code cleanup profile on this document (Ctrl+K, Ctrl+E).</summary>
    [RelayCommand]
    private void Cleanup() => CleanupRequested?.Invoke();

    public event Action? CleanupRequested;
}
