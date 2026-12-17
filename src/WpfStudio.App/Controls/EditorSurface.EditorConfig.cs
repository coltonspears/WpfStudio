using System.ComponentModel;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls;

/// <summary>
/// Follows the document's own indentation (its <c>.editorconfig</c>, or a choice from the status bar) rather than only the
/// editor settings, and applies save-time formatting as one undo step.
/// </summary>
public sealed partial class EditorSurface
{
    private void AttachEditorConfig(EditorViewModel model)
    {
        model.PropertyChanged += EditorConfigChanged;
        model.ApplyReplacementSteps = ApplyReplacementSteps;
        ApplyIndentation(model, model.Preferences);
    }

    private void DetachEditorConfig(EditorViewModel model)
    {
        model.PropertyChanged -= EditorConfigChanged;
        if (model.ApplyReplacementSteps == ApplyReplacementSteps) model.ApplyReplacementSteps = null;
    }

    private void EditorConfigChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(EditorViewModel.Indentation) or nameof(EditorViewModel.ColumnGuide) && sender is EditorViewModel model && ReferenceEquals(model, _attached))
            ApplyIndentation(model, model.Preferences);
    }

    /// <summary>The Tab key, new lines, pasted lines and the indentation guides use the document's indentation; a tab is as wide as one level.</summary>
    private void ApplyIndentation(EditorViewModel? model, EditorPreferences? preferences)
    {
        if (model is not null)
        {
            var indentation = model.Indentation;
            Options.IndentationSize = indentation.Size;
            Options.ConvertTabsToSpaces = indentation.UseSpaces;
        }
        else if (preferences is not null)
        {
            Options.IndentationSize = preferences.TabSize;
            Options.ConvertTabsToSpaces = preferences.InsertSpaces;
        }
        // max_line_length draws the column guide even when the setting is off.
        if (model?.ColumnGuide is { } column)
        {
            Options.ShowColumnRuler = true;
            Options.ColumnRulerPosition = column;
        }
        else if (preferences is not null)
        {
            Options.ShowColumnRuler = preferences.ShowColumnRuler;
            Options.ColumnRulerPosition = preferences.ColumnRulerPosition;
        }
    }

    /// <summary>Applies the batches in order inside one document update, so they undo together and the caret moves with the text.</summary>
    private bool ApplyReplacementSteps(IReadOnlyList<IReadOnlyList<TextReplacement>> steps)
    {
        if (ViewModel is null || IsReadOnly || Text != ViewModel.State.Content) return false;
        using (Document.RunUpdate())
            foreach (var step in steps)
                foreach (var edit in step.OrderByDescending(edit => edit.Start)) Document.Replace(edit.Start, edit.Length, edit.Text);
        return true;
    }
}
