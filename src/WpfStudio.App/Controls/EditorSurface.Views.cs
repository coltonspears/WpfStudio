namespace WpfStudio.App.Controls;

/// <summary>Two editors on one file share its text, undo steps and problems; each has a caret, a selection and a place of its own.</summary>
public partial class EditorSurface
{
    /// <summary>Set before it gets its file: this view was added to one that is there, and leaves the lead to it.</summary>
    internal bool IsSecondView { get; init; }

    /// <summary>
    /// Whether this is the view of its file that was used last. What is asked of the file, such as a place to go to or a snippet to
    /// insert, is asked of that view, and the caret the rest of the window knows is its caret.
    /// </summary>
    internal bool Leads => _attached is { } model && ReferenceEquals(model.LeadingEditor, this);

    internal void TakeLead()
    {
        if (_attached is not { } model || Leads) return;
        model.LeadingEditor = this;
        model.TextCommandRunner = RunTextCommand;
        model.ApplyReplacements = ApplyReplacements;
        model.ApplyReplacementSteps = ApplyReplacementSteps;
        model.MemberSnippetInserter = InsertRequestedMember;
        model.NamePrompter = Renaming.AskAsync;
        if (_syncing) return;
        model.UpdateSelection(SelectionStart, SelectionLength);
        model.ReportCaret(TextArea.Caret.Line, TextArea.Caret.Column, CaretOffset);
    }
}
