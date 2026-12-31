using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.Features.EditorFonts;
using WpfStudio.App.Services;

namespace WpfStudio.App.Controls;

/// <summary>Applies the view model's <see cref="EditorPreferences"/> to this editor, live, and zooms the editor font with Ctrl+wheel.</summary>
public sealed partial class EditorSurface
{
    private readonly PlainTextTransformer _plainText = new();
    private EditorPreferences? _observedPreferences;
    private bool _hidesDocumentation;

    /// <summary>
    /// Whether this editor draws ligatures. What repeats its code elsewhere, such as the pinned scope lines, does as it does.
    /// </summary>
    internal bool HasLigatures => !TextArea.TextView.LineTransformers.Contains(_plainText);

    // XAML creates this control, so it cannot take the instance in a constructor. The view model is how it reaches everything
    // else, and unlike an inherited property or an ancestor binding that also works in a floating document window.
    private void ObservePreferences(bool observe)
    {
        var preferences = observe ? ViewModel?.Preferences : null;
        if (ReferenceEquals(preferences, _observedPreferences)) return;
        if (_observedPreferences is { } previous) previous.PropertyChanged -= PreferencesChanged;
        _observedPreferences = preferences;
        if (preferences is null) return;
        preferences.PropertyChanged += PreferencesChanged;
        ApplyPreferences(preferences);
    }

    private void PreferencesChanged(object? sender, PropertyChangedEventArgs e) { if (_observedPreferences is { } preferences) ApplyPreferences(preferences); }

    private void ApplyPreferences(EditorPreferences preferences)
    {
        FontFamily = preferences.EditorFont;
        FontSize = preferences.FontSize;
        // Only the text and its margins: what stands over the text, such as the find panel, keeps its own height of line and weight.
        TextArea.FontFamily = preferences.EditorLineFont;
        TextArea.FontWeight = preferences.EditorFontWeight;
        ApplyLigatures(preferences);
        // Hidden rather than removed, so the breakpoint and change margins keep their places beside it.
        foreach (var numbers in TextArea.LeftMargins.OfType<LineNumberMargin>()) numbers.Visibility = preferences.ShowLineNumbers ? Visibility.Visible : Visibility.Collapsed;
        Options.HighlightCurrentLine = preferences.HighlightCurrentLine;
        WordWrap = preferences.WordWrap;
        Options.ShowSpaces = Options.ShowTabs = preferences.ShowWhitespace;
        Options.ShowEndOfLine = preferences.ShowLineEndings;
        ApplyIndentation(ViewModel, preferences); // Indentation and the column guide follow the document's .editorconfig.
        Options.AllowScrollBelowDocument = preferences.ScrollBelowDocument;
        Options.CutCopyWholeLine = preferences.CutCopyWholeLine;
        Options.EnableTextDragDrop = preferences.EnableTextDragDrop;
        Options.HideCursorWhileTyping = preferences.HideCursorWhileTyping;
        if (ViewModel is { } vm && ReferenceEquals(_attached, vm))
        {
            if (preferences.ShowFolding && !_folding.IsInstalled) _folding.Install();
            else if (!preferences.ShowFolding && _folding.IsInstalled) _folding.Uninstall(vm.State);

            if (_hidesDocumentation != preferences.ShouldHideDocumentation)
            {
                _hidesDocumentation = preferences.ShouldHideDocumentation;
                _folding.Refresh();
            }

            _documentation.ApplyPreferences();
        }
        Brackets.ApplyPreferences();
        Spelling.ApplyPreferences();
        TextArea.TextView.InvalidateLayer(ICSharpCode.AvalonEdit.Rendering.KnownLayer.Background); // The messages of problems.
        Uses.Reset();
        _guides.Refresh(); // Bracket, occurrence and indentation guides each have a setting.
    }

    private void ApplyLigatures(EditorPreferences preferences)
    {
        var transformers = TextArea.TextView.LineTransformers;

        if (preferences.ShouldDrawLigatures)
        {
            transformers.Remove(_plainText);
        }
        else if (!transformers.Contains(_plainText))
        {
            transformers.Add(_plainText);
        }
    }

    /// <summary>Applies tidying edits as one undoable change, so the caret and selection stay in place.</summary>
    private bool ApplyReplacements(IReadOnlyList<WpfStudio.Core.Text.TextReplacement> edits)
    {
        if (ViewModel is null || IsReadOnly || Text != ViewModel.State.Content) return false;
        using (Document.RunUpdate())
            foreach (var edit in edits.OrderByDescending(edit => edit.Start)) Document.Replace(edit.Start, edit.Length, edit.Text);
        return true;
    }

    // Whitespace marks and the column guide use quiet theme colours; the brushes change colour with the theme.
    private void InitializePreferenceChrome()
    {
        TextArea.TextView.SetResourceReference(ICSharpCode.AvalonEdit.Rendering.TextView.NonPrintableCharacterBrushProperty, "FoldMarkerBrush");
        if (TryFindResource("StrongBorderBrush") is Brush ruler) TextArea.TextView.ColumnRulerPen = new Pen(ruler, 1);
        PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            if (ViewModel?.Preferences is { } preferences) (e.Delta > 0 ? preferences.ZoomInCommand : preferences.ZoomOutCommand).Execute(null);
            e.Handled = true;
        };
    }
}
