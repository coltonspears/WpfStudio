using System.ComponentModel.Design;
using System.Windows.Documents;
using System.Windows.Input;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Editor.Commanding;
using Microsoft.VisualStudio.Text.Editor.Commanding.Commands;
using static Microsoft.VisualStudio.VSConstants;

namespace WpfStudio.Extensions.Host.Editing.Commands;

/// <summary>
/// The commands of the editor that extensions can see and change.
/// </summary>
internal static class EditorCommands
{
    private static readonly EditorCommand[] s_all =
    [
        Of(VSStd2KCmdID.BACKSPACE, EditingCommands.Backspace, (view, buffer) => new BackspaceKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.DELETE, EditingCommands.Delete, (view, buffer) => new DeleteKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.RETURN, EditingCommands.EnterParagraphBreak, (view, buffer) => new ReturnKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.RETURN, EditingCommands.EnterLineBreak, (view, buffer) => new ReturnKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.TAB, EditingCommands.TabForward, (view, buffer) => new TabKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.BACKTAB, EditingCommands.TabBackward, (view, buffer) => new BackTabKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.LEFT, EditingCommands.MoveLeftByCharacter, (view, buffer) => new LeftKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.RIGHT, EditingCommands.MoveRightByCharacter, (view, buffer) => new RightKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.UP, EditingCommands.MoveUpByLine, (view, buffer) => new UpKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.DOWN, EditingCommands.MoveDownByLine, (view, buffer) => new DownKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.BOL, EditingCommands.MoveToLineStart, (view, buffer) => new LineStartCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.EOL, EditingCommands.MoveToLineEnd, (view, buffer) => new LineEndCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.BOL_EXT, EditingCommands.SelectToLineStart, (view, buffer) => new LineStartExtendCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.EOL_EXT, EditingCommands.SelectToLineEnd, (view, buffer) => new LineEndExtendCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.HOME, EditingCommands.MoveToDocumentStart, (view, buffer) => new DocumentStartCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.END, EditingCommands.MoveToDocumentEnd, (view, buffer) => new DocumentEndCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.PAGEUP, EditingCommands.MoveUpByPage, (view, buffer) => new PageUpKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.PAGEDN, EditingCommands.MoveDownByPage, (view, buffer) => new PageDownKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.DELETEWORDLEFT, EditingCommands.DeletePreviousWord, (view, buffer) => new WordDeleteToStartCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.DELETEWORDRIGHT, EditingCommands.DeleteNextWord, (view, buffer) => new WordDeleteToEndCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.CANCEL, null, (view, buffer) => new EscapeKeyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.FORMATDOCUMENT, null, (view, buffer) => new FormatDocumentCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.FORMATSELECTION, null, (view, buffer) => new FormatSelectionCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.RENAME, null, (view, buffer) => new RenameCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.COMMENT_BLOCK, null, (view, buffer) => new CommentSelectionCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.COMMENTBLOCK, null, (view, buffer) => new CommentSelectionCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.UNCOMMENT_BLOCK, null, (view, buffer) => new UncommentSelectionCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.UNCOMMENTBLOCK, null, (view, buffer) => new UncommentSelectionCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.COMPLETEWORD, null, (view, buffer) => new CommitUniqueCompletionListItemCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.SHOWMEMBERLIST, null, (view, buffer) => new InvokeCompletionListCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.PARAMINFO, null, (view, buffer) => new InvokeSignatureHelpCommandArgs(view, buffer)),
        Of(VSStd97CmdID.GotoDefn, null, (view, buffer) => new GoToDefinitionCommandArgs(view, buffer)),
        Of(VSStd97CmdID.FindReferences, null, (view, buffer) => new FindReferencesCommandArgs(view, buffer)),
        Of(VSStd97CmdID.Copy, ApplicationCommands.Copy, (view, buffer) => new CopyCommandArgs(view, buffer)),
        Of(VSStd97CmdID.Cut, ApplicationCommands.Cut, (view, buffer) => new CutCommandArgs(view, buffer)),
        Of(VSStd97CmdID.Paste, ApplicationCommands.Paste, (view, buffer) => new PasteCommandArgs(view, buffer)),
        Of(VSStd97CmdID.Delete, ApplicationCommands.Delete, (view, buffer) => new DeleteKeyCommandArgs(view, buffer)),
        Of(VSStd97CmdID.Undo, ApplicationCommands.Undo, (view, buffer) => new UndoCommandArgs(view, buffer)),
        Of(VSStd97CmdID.Redo, ApplicationCommands.Redo, (view, buffer) => new RedoCommandArgs(view, buffer)),
        Of(VSStd97CmdID.SelectAll, ApplicationCommands.SelectAll, (view, buffer) => new SelectAllCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.COPY, ApplicationCommands.Copy, (view, buffer) => new CopyCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.CUT, ApplicationCommands.Cut, (view, buffer) => new CutCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.PASTE, ApplicationCommands.Paste, (view, buffer) => new PasteCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.UNDO, ApplicationCommands.Undo, (view, buffer) => new UndoCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.REDO, ApplicationCommands.Redo, (view, buffer) => new RedoCommandArgs(view, buffer)),
        Of(VSStd2KCmdID.SELECTALL, ApplicationCommands.SelectAll, (view, buffer) => new SelectAllCommandArgs(view, buffer))
    ];

    /// <summary>
    /// The command for a typed character, which carries the character with it.
    /// </summary>
    public static CommandID Type { get; } = new(VSStd2K, (int)VSStd2KCmdID.TYPECHAR);

    /// <summary>
    /// The command for Escape.
    /// </summary>
    public static CommandID Cancel { get; } = new(VSStd2K, (int)VSStd2KCmdID.CANCEL);

    /// <summary>
    /// Goes to what the caret is on.
    /// </summary>
    public static CommandID GoToDefinition { get; } = new(GUID_VSStandardCommandSet97, (int)VSStd97CmdID.GotoDefn);

    /// <summary>
    /// Finds where it is used.
    /// </summary>
    public static CommandID FindReferences { get; } = new(GUID_VSStandardCommandSet97, (int)VSStd97CmdID.FindReferences);

    /// <summary>
    /// Lays out the text.
    /// </summary>
    public static CommandID FormatDocument { get; } = new(VSStd2K, (int)VSStd2KCmdID.FORMATDOCUMENT);

    /// <summary>
    /// Lays out the selected text.
    /// </summary>
    public static CommandID FormatSelection { get; } = new(VSStd2K, (int)VSStd2KCmdID.FORMATSELECTION);

    /// <summary>
    /// Gives what the caret is on another name.
    /// </summary>
    public static CommandID Rename { get; } = new(VSStd2K, (int)VSStd2KCmdID.RENAME);

    /// <summary>
    /// Turns the selected lines into comments.
    /// </summary>
    public static CommandID Comment { get; } = new(VSStd2K, (int)VSStd2KCmdID.COMMENT_BLOCK);

    /// <summary>
    /// The same, as older extensions know it.
    /// </summary>
    public static CommandID CommentOlder { get; } = new(VSStd2K, (int)VSStd2KCmdID.COMMENTBLOCK);

    /// <summary>
    /// Turns comments into code.
    /// </summary>
    public static CommandID Uncomment { get; } = new(VSStd2K, (int)VSStd2KCmdID.UNCOMMENT_BLOCK);

    /// <summary>
    /// The same, as older extensions know it.
    /// </summary>
    public static CommandID UncommentOlder { get; } = new(VSStd2K, (int)VSStd2KCmdID.UNCOMMENTBLOCK);

    /// <summary>
    /// Finishes the word.
    /// </summary>
    public static CommandID Complete { get; } = new(VSStd2K, (int)VSStd2KCmdID.COMPLETEWORD);

    /// <summary>
    /// Shows what could be typed.
    /// </summary>
    public static CommandID ShowMembers { get; } = new(VSStd2K, (int)VSStd2KCmdID.SHOWMEMBERLIST);

    /// <summary>
    /// Shows the parameters of a call.
    /// </summary>
    public static CommandID ShowParameters { get; } = new(VSStd2K, (int)VSStd2KCmdID.PARAMINFO);

    /// <summary>
    /// Finds the command that WPF knows, or null.
    /// </summary>
    /// <param name="routed">WPF's command.</param>
    public static EditorCommand? Find(ICommand routed) => s_all.FirstOrDefault(command => ReferenceEquals(command.Routed, routed));

    /// <summary>
    /// Finds the command that extensions know, or null.
    /// </summary>
    /// <param name="id">Its id.</param>
    public static EditorCommand? Find(CommandID id) => s_all.FirstOrDefault(command => command.Id.Equals(id));

    private static EditorCommand Of<T>(VSStd2KCmdID id, RoutedCommand? routed, Func<ITextView, ITextBuffer, T> describe)
        where T : EditorCommandArgs => new(new CommandID(VSStd2K, (int)id), routed, (handlers, next) => handlers.Execute(describe, next));

    private static EditorCommand Of<T>(VSStd97CmdID id, RoutedCommand? routed, Func<ITextView, ITextBuffer, T> describe)
        where T : EditorCommandArgs => new(new CommandID(GUID_VSStandardCommandSet97, (int)id), routed, (handlers, next) => handlers.Execute(describe, next));
}
