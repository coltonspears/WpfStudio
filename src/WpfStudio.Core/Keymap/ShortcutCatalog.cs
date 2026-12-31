using System.Text;

namespace WpfStudio.Core.Keymap;

/// <summary>A command the keymap can bind: its id, the name shown in Settings, and the menu it belongs to.</summary>
public sealed record KeymapCommand(string Id, string Name, string Category);

/// <summary>
/// Command ids, their names, and the two-key shortcuts Visual Studio users type all day. A command id is the binding path
/// of the window's command ("FormatCommand", "Debugger.StopCommand"), followed by ":" and the parameter when the
/// binding passes one ("ShowToolCommand:Terminal"). Ids starting with "Editor." act on the code editor that has focus.
/// </summary>
public static class ShortcutCatalog
{
    public const string CommentSelection = "Editor.CommentSelection", UncommentSelection = "Editor.UncommentSelection",
        ToggleLineComment = "Editor.ToggleComment", ToggleOutlining = "Editor.ToggleOutlining";

    /// <summary>
    /// Opens the hidden documentation comment at the caret, or hides it again.
    /// </summary>
    public const string ToggleDocumentation = "Editor.ToggleDocumentation";

    public static string CommandId(string path, string? parameter) => string.IsNullOrEmpty(parameter) ? path : path + ":" + parameter;

    /// <summary>The binding path and the parameter (null when there is none) of a command id.</summary>
    public static (string Path, string? Parameter) Split(string id)
    {
        var colon = id.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? (id, null) : (id[..colon], id[(colon + 1)..]);
    }

    public static bool IsEditorCommand(string id) => id.StartsWith("Editor.", StringComparison.Ordinal);

    // Names as the menus and the command palette write them, so a command is found under the same words everywhere.
    private static readonly Dictionary<string, (string Category, string Name)> Names = new(StringComparer.Ordinal)
    {
        ["QuickOpenCommand"] = ("File", "Go to file…"),
        ["CommandPaletteCommand"] = ("View", "Command palette"),
        ["OpenFileCommand"] = ("File", "Open file…"),
        ["OpenWorkspaceCommand"] = ("File", "Open solution or project…"),
        ["Solutions.ShowCommand"] = ("File", "Switch solution…"),
        ["ShowBranchStatusCommand"] = ("Tools", "Switch or create a Git branch…"),
        ["SaveCommand"] = ("File", "Save"),
        ["SaveAllCommand"] = ("File", "Save all"),
        ["SaveAsIsCommand"] = ("File", "Save without formatting"),
        ["CloseActiveCommand"] = ("File", "Close document"),
        ["ReopenClosedTabCommand"] = ("File", "Reopen closed tab"),
        ["LocalHistoryForFileCommand"] = ("File", "Local history for this file"),
        ["NewWpfItemCommand"] = ("File", "New WPF item…"),
        ["BuildCommand"] = ("Build", "Build solution"),
        ["BuildCurrentProjectCommand"] = ("Build", "Build current project"),
        ["OpenSelectedProjectPropertiesCommand"] = ("Build", "Project properties…"),
        ["RunTestAtCaretCommand"] = ("Test", "Run test at caret"),
        ["DebugTestAtCaretCommand"] = ("Test", "Debug test at caret"),
        ["NextUncoveredCommand"] = ("Test", "Next uncovered line"),
        ["PreviousUncoveredCommand"] = ("Test", "Previous uncovered line"),
        ["DebugCommand"] = ("Debug", "Start debugging"),
        ["RunCommand"] = ("Debug", "Run without debugging"),
        ["Debugger.StopCommand"] = ("Debug", "Stop debugging"),
        ["RestartDebuggingCommand"] = ("Debug", "Restart debugging"),
        ["Debugger.StepOverCommand"] = ("Debug", "Step over"),
        ["Debugger.StepIntoCommand"] = ("Debug", "Step into"),
        ["Debugger.StepOutCommand"] = ("Debug", "Step out"),
        ["RunToCursorCommand"] = ("Debug", "Run to cursor"),
        ["Breakpoints.ToggleCommand"] = ("Debug", "Toggle breakpoint"),
        ["Breakpoints.DeleteAllCommand"] = ("Debug", "Delete all breakpoints"),
        ["GoToDefinitionCommand"] = ("Code", "Go to definition"),
        ["GoToImplementationCommand"] = ("Code", "Go to implementation"),
        ["CopyWebLinkCommand"] = ("Edit", "Copy link to the selected lines"),
        ["OpenWebLinkCommand"] = ("Edit", "Open the selected lines in the browser"),
        ["ShowLineHistoryCommand"] = ("Edit", "History of the selected lines"),
        ["CopyPathWithLineCommand"] = ("Edit", "Copy path with line"),
        ["CopyQualifiedNameCommand"] = ("Edit", "Copy name in full"),
        ["SafeDeleteCommand"] = ("Code", "Safe delete"),
        ["GoToTypeDefinitionCommand"] = ("Code", "Go to type definition"),
        ["GoToTestCommand"] = ("Tests", "Go to test or tested type"),
        ["PeekDefinitionCommand"] = ("Code", "Peek definition"),
        ["FindReferencesCommand"] = ("Code", "Find references"),
        ["FindCallersCommand"] = ("Code", "Find callers"),
        ["GoToSymbolCommand"] = ("Code", "Go to symbol…"),
        ["ShowFileStructureCommand"] = ("Code", "File structure…"),
        ["OpenMemberListCommand"] = ("Code", "Members of this type…"),
        ["SwitchRelatedCommand"] = ("Code", "Switch view ⇄ view model"),
        ["RenameSymbolCommand"] = ("Code", "Rename symbol…"),
        ["FormatCommand"] = ("Code", "Format document"),
        ["FormatSelectionCommand"] = ("Code", "Format selection"),
        ["CleanupActiveDocumentCommand"] = ("Code", "Clean up document"),
        ["RefactorCommand:OrganizeUsings"] = ("Code", "Remove and sort usings"),
        ["NextIssueCommand"] = ("Code", "Next problem in file"),
        ["PreviousIssueCommand"] = ("Code", "Previous problem in file"),
        ["NextErrorCommand"] = ("Code", "Next error in workspace"),
        ["PreviousErrorCommand"] = ("Code", "Previous error in workspace"),
        ["NavigateBackCommand"] = ("Navigate", "Navigate back"),
        ["NavigateForwardCommand"] = ("Navigate", "Navigate forward"),
        ["ShowRecentFilesCommand"] = ("Navigate", "Recent files…"),
        ["ShowRecentLocationsCommand"] = ("Navigate", "Recent locations…"),
        ["LastEditCommand"] = ("Navigate", "Go to last edit"),
        ["GoToLineCommand"] = ("Navigate", "Go to line…"),
        ["ReplaceInFilesCommand"] = ("Edit", "Replace in files…"),
        ["ToggleBookmarkCommand"] = ("Edit", "Toggle bookmark"),
        ["NextBookmarkCommand"] = ("Edit", "Next bookmark"),
        ["PreviousBookmarkCommand"] = ("Edit", "Previous bookmark"),
        ["ShowBookmarksCommand"] = ("Edit", "Show bookmarks"),
        ["ExtendSelectionCommand"] = ("Edit", "Extend selection"),
        ["ShrinkSelectionCommand"] = ("Edit", "Shrink selection"),
        ["InsertSnippetCommand"] = ("Edit", "Insert snippet…"),
        ["EditTextCommand:MatchingBracket"] = ("Edit", "Go to the matching bracket or tag"),
        ["EditTextCommand:SelectToMatchingBracket"] = ("Edit", "Select to the matching bracket or tag"),
        ["EditTextCommand:NextUse"] = ("Edit", "Next use of the name at the caret"),
        ["EditTextCommand:PreviousUse"] = ("Edit", "Previous use of the name at the caret"),
        ["EditTextCommand:JoinLines"] = ("Edit", "Join lines"),
        ["EditTextCommand:SortLines"] = ("Edit", "Sort the selected lines"),
        ["EditTextCommand:SortLinesDescending"] = ("Edit", "Sort the selected lines, Z to A"),
        ["EditTextCommand:RemoveDuplicateLines"] = ("Edit", "Remove repeated lines"),
        ["EditTextCommand:Uppercase"] = ("Edit", "Make uppercase"),
        ["EditTextCommand:Lowercase"] = ("Edit", "Make lowercase"),
        [CommentSelection] = ("Edit", "Comment selection"),
        [UncommentSelection] = ("Edit", "Uncomment selection"),
        [ToggleLineComment] = ("Edit", "Toggle line comment"),
        [ToggleOutlining] = ("View", "Collapse or expand the current block"),
        [ToggleDocumentation] = ("View", "Open or hide the documentation comment at the caret"),
        ["CollapseToDefinitionsCommand"] = ("View", "Collapse to definitions"),
        ["CollapseAllCommand"] = ("View", "Collapse all regions"),
        ["ExpandAllCommand"] = ("View", "Expand all regions"),
        ["ToggleSplitCommand"] = ("View", "Split XAML and preview"),
        ["SplitEditorCommand:Below"] = ("Window", "Second view of the file below"),
        ["SplitEditorCommand:Beside"] = ("Window", "Second view of the file beside"),
        ["ToggleEditorOptionCommand:WordWrap"] = ("View", "Word wrap"),
        ["ToggleEditorOptionCommand:ShowWhitespace"] = ("View", "White space"),
        ["ToggleEditorOptionCommand:ShouldHideDocumentation"] = ("View", "Hide or show documentation comments"),
        ["ToggleFullScreenCommand"] = ("View", "Full screen"),
        ["TogglePaneRoomCommand"] = ("View", "Enlarge or restore the tool pane"),
        ["ToggleToolPanesCommand"] = ("View", "Hide or show the tool panes"),
        ["NextMemberCommand"] = ("Code", "Next member"),
        ["PreviousMemberCommand"] = ("Code", "Previous member"),
        ["NextChangeCommand"] = ("Code", "Next change since the last commit"),
        ["PreviousChangeCommand"] = ("Code", "Previous change since the last commit"),
        ["ShowToolCommand:Terminal"] = ("View", "Terminal"),
        ["ShowToolCommand:Problems"] = ("View", "Problems"),
        ["OpenSettingsCommand"] = ("Tools", "Settings"),
        ["SendToAgentCommand"] = ("Agents", "Send file to agent"),
    };

    /// <summary>The name and menu of a command; a command this does not know is named from its id ("Debugger.StepOverCommand" reads "Step over").</summary>
    public static KeymapCommand Describe(string id)
    {
        if (Names.TryGetValue(id, out var known)) return new(id, known.Name, known.Category);
        var (path, parameter) = Split(id);
        var dot = path.LastIndexOf('.');
        var owner = dot < 0 ? "" : path[..dot];
        var name = Words(path[(dot + 1)..].EndsWith("Command", StringComparison.Ordinal) ? path[(dot + 1)..^"Command".Length] : path[(dot + 1)..]);
        if (!string.IsNullOrEmpty(parameter)) name += " (" + parameter + ")";
        var category = owner.Length > 0 ? Words(owner.Split('.')[0]) : "Other";
        return new(id, name.Length == 0 ? id : name, category);
    }

    // "StepOver" → "Step over": the first word keeps its capital, the rest are lower case.
    private static string Words(string pascal)
    {
        var text = new StringBuilder(pascal.Length + 4);
        for (int index = 0; index < pascal.Length; index++)
        {
            var letter = pascal[index];
            if (index > 0 && char.IsUpper(letter) && char.IsLower(pascal[index - 1])) text.Append(' ').Append(char.ToLowerInvariant(letter));
            else text.Append(letter);
        }
        return text.ToString();
    }

    /// <summary>
    /// Visual Studio's two-key shortcuts for commands this IDE has. They are added to the window's own shortcuts; where a
    /// command already has a one-key shortcut (Ctrl+Shift+F for format), both work.
    /// </summary>
    public static IReadOnlyList<(string Id, string Shortcut)> VisualStudioChords { get; } =
    [
        (CommentSelection, "Ctrl+K, Ctrl+C"),
        (UncommentSelection, "Ctrl+K, Ctrl+U"),
        (ToggleLineComment, "Ctrl+K, Ctrl+/"),
        ("FormatCommand", "Ctrl+K, Ctrl+D"),
        ("FormatSelectionCommand", "Ctrl+K, Ctrl+F"),
        ("ToggleBookmarkCommand", "Ctrl+K, Ctrl+K"),
        ("SaveAsIsCommand", "Ctrl+K, Ctrl+Shift+S"),
        ("NextBookmarkCommand", "Ctrl+K, Ctrl+N"),
        ("PreviousBookmarkCommand", "Ctrl+K, Ctrl+P"),
        ("ShowBookmarksCommand", "Ctrl+K, Ctrl+W"),
        ("InsertSnippetCommand", "Ctrl+K, Ctrl+X"),
        ("FindCallersCommand", "Ctrl+K, Ctrl+T"),
        ("RenameSymbolCommand", "Ctrl+R, Ctrl+R"),
        ("RefactorCommand:OrganizeUsings", "Ctrl+R, Ctrl+G"),
        ("RunTestAtCaretCommand", "Ctrl+R, T"),
        ("DebugTestAtCaretCommand", "Ctrl+R, Ctrl+T"),
        (ToggleOutlining, "Ctrl+M, Ctrl+M"),
        (ToggleDocumentation, "Ctrl+M, Ctrl+D"),
        ("CollapseToDefinitionsCommand", "Ctrl+M, Ctrl+O"),
        ("CollapseAllCommand", "Ctrl+M, Ctrl+A"),
        ("ExpandAllCommand", "Ctrl+M, Ctrl+L"),
        ("ToggleEditorOptionCommand:WordWrap", "Ctrl+E, Ctrl+W"),
        ("ToggleEditorOptionCommand:ShowWhitespace", "Ctrl+R, Ctrl+W"),
        ("ShowToolCommand:Problems", "Ctrl+\\, E"),
        ("ShowToolCommand:Problems", "Ctrl+\\, Ctrl+E"),
        ("EditTextCommand:JoinLines", "Shift+Alt+L, Shift+Alt+J"),
        ("EditTextCommand:SortLines", "Shift+Alt+L, Shift+Alt+S"),
    ];

    /// <summary>The shortcuts of code cleanup, which the window has had since before the keymap: Ctrl+K, then Ctrl+E or E.</summary>
    public static IReadOnlyList<string> CleanupChords { get; } = ["Ctrl+K, Ctrl+E", "Ctrl+K, E"];
}
