namespace WpfStudio.Workspace.AppKeys;

/// <summary>A gesture a control handles itself while it has focus, and what it does with it.</summary>
public sealed record AppKeysHandledGesture(AppKeysGesture Gesture, string Does);

/// <summary>
/// What WPF itself binds: the gestures of its built-in commands (<c>ApplicationCommands</c>, <c>NavigationCommands</c>,
/// <c>ComponentCommands</c>; <c>EditingCommands</c> and <c>MediaCommands</c> have none of their own), the gestures the text editor
/// of <c>TextBox</c> and <c>RichTextBox</c> binds to <c>EditingCommands</c>, and the keys <c>TextBox</c>, <c>RichTextBox</c>,
/// <c>ListBox</c> and <c>ComboBox</c> handle while they have focus. Written from WPF's documented gestures and its reference
/// source; a command's gesture works where a <c>CommandBinding</c> for it is on the route of the focused element.
/// </summary>
public static class AppKeysBuiltIns
{
    /// <summary>The owners in the order <c>CommandConverter</c> searches them for a name written without its owner, such as <c>Command="Save"</c>.</summary>
    public static readonly IReadOnlyList<string> Owners = ["NavigationCommands", "ApplicationCommands", "ComponentCommands", "EditingCommands", "MediaCommands"];

    // Name, then the command's own gestures separated by ';' (none after a bare name).
    private static readonly string[] Navigation = ["BrowseBack=Alt+Left;Backspace", "BrowseForward=Alt+Right;Shift+Backspace", "BrowseHome=Alt+Home;BrowserHome",
        "BrowseStop=Alt+Esc;BrowserStop", "Refresh=F5", "Favorites=Ctrl+I", "Search=F3", "IncreaseZoom", "DecreaseZoom", "Zoom", "NextPage", "PreviousPage",
        "FirstPage", "LastPage", "GoToPage", "NavigateJournal"];

    private static readonly string[] Application = ["Cut=Ctrl+X;Shift+Delete", "Copy=Ctrl+C;Ctrl+Insert", "Paste=Ctrl+V;Shift+Insert", "Undo=Ctrl+Z", "Redo=Ctrl+Y",
        "Delete=Del", "Find=Ctrl+F", "Replace=Ctrl+H", "Help=F1", "New=Ctrl+N", "Open=Ctrl+O", "Save=Ctrl+S", "SaveAs", "Close", "Print=Ctrl+P", "CancelPrint",
        "PrintPreview=Ctrl+F2", "Properties=F4", "ContextMenu=Shift+F10;Apps", "CorrectionList", "SelectAll=Ctrl+A", "Stop=Esc", "NotACommand"];

    private static readonly string[] Component = ["ScrollPageLeft", "ScrollPageRight", "ScrollPageUp=PageUp", "ScrollPageDown=PageDown", "ScrollByLine",
        "MoveLeft=Left", "MoveRight=Right", "MoveUp=Up", "MoveDown=Down", "ExtendSelectionUp=Shift+Up", "ExtendSelectionDown=Shift+Down",
        "ExtendSelectionLeft=Shift+Left", "ExtendSelectionRight=Shift+Right", "MoveToHome=Home", "MoveToEnd=End", "MoveToPageUp=PageUp",
        "MoveToPageDown=PageDown", "SelectToHome=Shift+Home", "SelectToEnd=Shift+End", "SelectToPageDown=Shift+PageDown", "SelectToPageUp=Shift+PageUp",
        "MoveFocusUp=Ctrl+Up", "MoveFocusDown=Ctrl+Down", "MoveFocusBack=Ctrl+Left", "MoveFocusForward=Ctrl+Right", "MoveFocusPageUp=Ctrl+PageUp",
        "MoveFocusPageDown=Ctrl+PageDown"];

    // EditingCommands carry no gestures; these are the ones the text editor binds for them inside a TextBox or RichTextBox.
    private static readonly string[] Editing = ["ToggleInsert=Insert", "Delete=Delete", "Backspace=Backspace;Shift+Backspace", "DeleteNextWord=Ctrl+Delete",
        "DeletePreviousWord=Ctrl+Backspace", "EnterParagraphBreak=Enter", "EnterLineBreak=Shift+Enter", "TabForward=Tab", "TabBackward=Shift+Tab",
        "MoveRightByCharacter=Right", "MoveLeftByCharacter=Left", "MoveRightByWord=Ctrl+Right", "MoveLeftByWord=Ctrl+Left", "MoveDownByLine=Down",
        "MoveUpByLine=Up", "MoveDownByParagraph=Ctrl+Down", "MoveUpByParagraph=Ctrl+Up", "MoveDownByPage=PageDown", "MoveUpByPage=PageUp",
        "MoveToLineStart=Home", "MoveToLineEnd=End", "MoveToDocumentStart=Ctrl+Home", "MoveToDocumentEnd=Ctrl+End", "SelectRightByCharacter=Shift+Right",
        "SelectLeftByCharacter=Shift+Left", "SelectRightByWord=Ctrl+Shift+Right", "SelectLeftByWord=Ctrl+Shift+Left", "SelectDownByLine=Shift+Down",
        "SelectUpByLine=Shift+Up", "SelectDownByParagraph=Ctrl+Shift+Down", "SelectUpByParagraph=Ctrl+Shift+Up", "SelectDownByPage=Shift+PageDown",
        "SelectUpByPage=Shift+PageUp", "SelectToLineStart=Shift+Home", "SelectToLineEnd=Shift+End", "SelectToDocumentStart=Ctrl+Shift+Home",
        "SelectToDocumentEnd=Ctrl+Shift+End", "ToggleBold=Ctrl+B", "ToggleItalic=Ctrl+I", "ToggleUnderline=Ctrl+U", "ToggleSubscript=Ctrl+OemPlus",
        "ToggleSuperscript=Ctrl+Shift+OemPlus", "IncreaseFontSize=Ctrl+OemCloseBrackets", "DecreaseFontSize=Ctrl+OemOpenBrackets", "ApplyFontSize",
        "ApplyFontFamily", "ApplyForeground", "ApplyBackground", "AlignLeft=Ctrl+L", "AlignCenter=Ctrl+E", "AlignRight=Ctrl+R", "AlignJustify=Ctrl+J",
        "ToggleBullets=Ctrl+Shift+L", "ToggleNumbering=Ctrl+Shift+N", "IncreaseIndentation=Ctrl+T", "DecreaseIndentation=Ctrl+Shift+T",
        "CorrectSpellingError", "IgnoreSpellingError"];

    private static readonly string[] Media = ["Play", "Pause", "Stop", "Record", "NextTrack", "PreviousTrack", "FastForward", "Rewind", "ChannelUp", "ChannelDown",
        "TogglePlayPause", "IncreaseVolume", "DecreaseVolume", "MuteVolume", "IncreaseTreble", "DecreaseTreble", "IncreaseBass", "DecreaseBass", "BoostBass",
        "IncreaseMicrophoneVolume", "DecreaseMicrophoneVolume", "MuteMicrophoneVolume", "ToggleMicrophoneOnOff", "Select"];

    /// <summary>"ApplicationCommands.Save" to its gestures, for every built-in command.</summary>
    private static readonly Dictionary<string, AppKeysGesture[]> Commands = BuildCommands();

    private static Dictionary<string, AppKeysGesture[]> BuildCommands()
    {
        var commands = new Dictionary<string, AppKeysGesture[]>(StringComparer.Ordinal);
        foreach (var (owner, names) in new[] { ("NavigationCommands", Navigation), ("ApplicationCommands", Application), ("ComponentCommands", Component),
            ("EditingCommands", Editing), ("MediaCommands", Media) })
            foreach (var spec in names)
            {
                var equals = spec.IndexOf('=', StringComparison.Ordinal);
                var name = equals < 0 ? spec : spec[..equals];
                commands[owner + "." + name] = equals < 0 ? [] : Gestures(spec[(equals + 1)..]);
            }
        return commands;
    }

    private static AppKeysGesture[] Gestures(string list) =>
        [.. list.Split(';').Select(text => AppKeysGestureText.TryParseKeyGesture(text, out var gesture, out _) ? gesture : throw new InvalidOperationException(text))];

    /// <summary>
    /// The built-in command a <c>Command</c> value names, as "ApplicationCommands.Save": an owner and a name, or a name alone, which
    /// <c>CommandConverter</c> looks up in <see cref="Owners"/> order (so "Stop" is <c>ApplicationCommands.Stop</c>). Null otherwise.
    /// </summary>
    public static string? Resolve(string text)
    {
        var value = text.Trim();
        if (value.Length == 0 || value.Contains(':', StringComparison.Ordinal)) return null;
        var dot = value.LastIndexOf('.');
        if (dot >= 0)
        {
            var owner = value[..dot];
            return Owners.Contains(owner) && Commands.ContainsKey(value) ? value : null;
        }
        foreach (var owner in Owners)
            if (Commands.ContainsKey(owner + "." + value)) return owner + "." + value;
        return null;
    }

    /// <summary>Whether "Owner.Name" is a built-in command.</summary>
    public static bool IsBuiltIn(string command) => Commands.ContainsKey(command);

    /// <summary>
    /// The gestures a built-in command carries, which work wherever a <c>CommandBinding</c> for it is on the focus route.
    /// <c>EditingCommands</c> carry none: <paramref name="inTextControls"/> adds the gestures the text editor binds for them,
    /// which work only inside a TextBox or RichTextBox.
    /// </summary>
    public static IReadOnlyList<AppKeysGesture> GesturesOf(string command, bool inTextControls = false)
    {
        if (!Commands.TryGetValue(command, out var gestures)) return [];
        return command.StartsWith("EditingCommands.", StringComparison.Ordinal) && !inTextControls ? [] : gestures;
    }

    // ------------------------------------------------------------------ Keys controls handle themselves

    /// <summary>The controls whose own keys can hide a binding further out.</summary>
    public static readonly IReadOnlyList<string> HandlingControls = ["TextBox", "RichTextBox", "ListBox", "ListView", "ComboBox"];

    private static readonly AppKeysHandledGesture[] TextBoxKeys = Handled(
        ("Backspace;Shift+Backspace;Delete;Ctrl+Delete;Ctrl+Backspace;Space;Shift+Space", "edits the text"), ("Insert", "switches insert and overwrite"),
        ("Ctrl+C;Ctrl+Insert", "copies the selection"), ("Ctrl+X;Shift+Delete", "cuts the selection"), ("Ctrl+V;Shift+Insert", "pastes"),
        ("Ctrl+Z;Alt+Backspace", "undoes typing"), ("Ctrl+Y", "redoes typing"), ("Ctrl+A", "selects all its text"),
        ("Left;Right;Up;Down;Home;End;PageUp;PageDown;Ctrl+Left;Ctrl+Right;Ctrl+Up;Ctrl+Down;Ctrl+Home;Ctrl+End;Alt+PageUp;Alt+PageDown;Alt+Ctrl+PageUp;Alt+Ctrl+PageDown",
            "moves the caret"),
        ("Shift+Left;Shift+Right;Shift+Up;Shift+Down;Shift+Home;Shift+End;Shift+PageUp;Shift+PageDown;Ctrl+Shift+Left;Ctrl+Shift+Right;Ctrl+Shift+Up;Ctrl+Shift+Down;Ctrl+Shift+Home;Ctrl+Shift+End;Alt+Shift+PageUp;Alt+Shift+PageDown;Alt+Ctrl+Shift+PageUp;Alt+Ctrl+Shift+PageDown",
            "extends the selection"));

    private static readonly AppKeysHandledGesture[] RichTextBoxKeys = [.. TextBoxKeys, .. Handled(
        ("Enter;Shift+Enter", "breaks the line"), ("Ctrl+B", "makes text bold"), ("Ctrl+I", "makes text italic"), ("Ctrl+U", "underlines text"),
        ("Ctrl+Space", "resets the formatting"), ("Ctrl+OemPlus;Ctrl+Shift+OemPlus", "toggles subscript or superscript"),
        ("Ctrl+OemCloseBrackets;Ctrl+OemOpenBrackets", "changes the font size"), ("Ctrl+L;Ctrl+E;Ctrl+R;Ctrl+J", "aligns the paragraph"),
        ("Ctrl+1;Ctrl+2;Ctrl+5", "sets the line spacing"), ("Ctrl+T;Ctrl+Shift+T", "changes the indentation"),
        ("Ctrl+Shift+L;Ctrl+Shift+N;Ctrl+Shift+R", "changes the list"), ("Ctrl+Shift+C;Ctrl+Shift+V", "copies or pastes formatting"))];

    private static readonly AppKeysHandledGesture[] ListBoxKeys = [.. Handled(("Ctrl+A", "selects all items when several may be selected")),
        .. Navigation4("Up;Down;Left;Right;Home;End;PageUp;PageDown", "moves between items"), .. Navigation4("Space", "selects the item")];

    private static readonly AppKeysHandledGesture[] ComboBoxKeys = [.. Handled(("Up;Down;Alt+Up;Alt+Down", "changes the item or opens the list"),
        ("F4;Ctrl+F4;Shift+F4", "opens the list"), ("PageUp;PageDown", "moves between items"), ("Ctrl+Oem5", "clears the selection")),
        .. Navigation4("Home;End;Left;Right", "moves between items when it is not editable")];

    private static AppKeysHandledGesture[] Handled(params (string Gestures, string Does)[] groups) =>
        [.. groups.SelectMany(group => Gestures(group.Gestures).Select(gesture => new AppKeysHandledGesture(gesture, group.Does)))];

    /// <summary>The keys with no modifier, Ctrl, Shift and Ctrl+Shift, as list navigation reads them.</summary>
    private static AppKeysHandledGesture[] Navigation4(string keys, string does) =>
        [.. Gestures(keys).SelectMany(gesture => new[] { AppKeysModifiers.None, AppKeysModifiers.Control, AppKeysModifiers.Shift, AppKeysModifiers.Control | AppKeysModifiers.Shift }
            .Select(modifiers => new AppKeysHandledGesture(gesture with { Modifiers = modifiers }, does)))];

    /// <summary>
    /// The gestures a control handles while it has focus, before a binding further out sees them. An editable ComboBox also has the
    /// keys of the TextBox inside it.
    /// </summary>
    public static IReadOnlyList<AppKeysHandledGesture> HandledBy(string control, bool editable = false) => control switch
    {
        "TextBox" => TextBoxKeys,
        "RichTextBox" => RichTextBoxKeys,
        "ListBox" or "ListView" => ListBoxKeys,
        "ComboBox" => editable ? [.. TextBoxKeys, .. ComboBoxKeys.Where(key => !TextBoxKeys.Any(text => text.Gesture == key.Gesture))] : ComboBoxKeys,
        _ => [],
    };

    /// <summary>What <paramref name="control"/> does with <paramref name="gesture"/>; null when it lets the gesture pass.</summary>
    public static string? Handles(string control, AppKeysGesture gesture, bool editable = false) =>
        gesture.IsMouse ? null : HandledBy(control, editable).FirstOrDefault(handled => handled.Gesture == gesture)?.Does;
}
