using static WpfStudio.App.Features.Extensions.Themes.ColorPart;

namespace WpfStudio.App.Features.Extensions.Themes;

/// <summary>
/// The names under which a theme of Visual Studio has the colors that WpfStudio needs. They are the names that Microsoft's MIT-licensed
/// converter for color themes writes, and those that themes made for Visual Studio 2026 have. For each color the first name that a
/// theme knows is used.
/// </summary>
internal static class ThemeSources
{
    private const string Window = "Environment";
    private const string NewerWindow = "Shell";
    private const string NewerFrame = "ShellInternal";
    private const string Controls = "CommonControls";
    private const string Editor = "Text Editor";
    private const string Code = "Roslyn Text Editor";

    /// <summary>
    /// Every name, the better ones first.
    /// </summary>
    public static IReadOnlyList<ColorSource> All { get; } =
    [
        // The window. Here Visual Studio keeps colors of text among the backgrounds too.
        new("WindowBrush", Window, "EnvironmentBackground", Background),
        new("WindowBrush", NewerWindow, "EnvironmentBackground", Background),
        new("WindowBrush", NewerFrame, "EnvironmentBackground", Background),
        new("WindowBrush", Window, "MainWindowActiveCaption", Background),
        new("SurfaceBrush", Window, "ToolWindowBackground", Background),
        new("SurfaceBrush", NewerWindow, "SolidBackgroundFillTertiary", Background),
        new("RaisedBrush", Controls, "Button", Background),
        new("HoverBrush", Window, "CommandBarMenuItemMouseOver", Background),
        new("PressedBrush", Window, "CommandBarMouseDownBackgroundBegin", Background),
        new("BorderBrush", Window, "ToolWindowBorder", Background),
        new("StrongBorderBrush", Controls, "ComboBoxBorder", Background),
        new("StrongBorderBrush", Controls, "ButtonBorderDefault", Background),
        new("TextBrush", Window, "ToolWindowText", Background),
        new("TextBrush", Window, "CommandBarTextActive", Background),
        new("MutedBrush", Window, "ToolWindowTabText", Background),
        new("MutedBrush", NewerWindow, "TextFillSecondary", Background),
        new("SubtleBrush", Window, "GrayText", Background),
        new("AccentBrush", NewerWindow, "AccentFillDefault", Background),
        new("AccentBrush", Window, "FileTabSelectedBorder", Background),
        new("AccentBrush", "SearchControl", "FocusedBorder", Background),
        new("SelectionBrush", "TreeView", "SelectedItemActive", Background),
        new("InactiveSelectionBrush", "TreeView", "SelectedItemInactive", Background),
        new("DebugBrush", Window, "StatusBarDebugging", Background),

        // The editor.
        new("EditorBrush", Editor, "Plain Text", Background),
        new("EditorLineBrush", Editor, "CurrentLineActiveFormat", Background),
        new("EditorSelectionBrush", Editor, "Selected Text", Background),
        new("GutterTextBrush", Editor, "Line Number", Foreground),
        new("BracketMatchBrush", Editor, "brace matching", Background),
        new("BracketMatchBorderBrush", Editor, "brace matching", Foreground),
        new("OccurrenceBrush", Editor, "MarkerFormatDefinition/HighlightedReference", Background),
        new("OccurrenceWriteBrush", Editor, "MarkerFormatDefinition/HighlightedWrittenReference", Background),
        new("FoldPlaceholderBackgroundBrush", Editor, "outlining.collapsehintadornment", Background),

        // Code.
        new("SyntaxKeyword", Editor, "Keyword", Foreground),
        new("SyntaxString", Editor, "String", Foreground),
        new("SyntaxComment", Editor, "Comment", Foreground),
        new("SyntaxNumber", Editor, "Number", Foreground),
        new("SyntaxType", Code, "class name", Foreground),
        new("SyntaxAttribute", Editor, "XAML Attribute", Foreground),
        new("SyntaxAttribute", Editor, "HTML Attribute Name", Foreground),
        new("SyntaxInterface", Code, "interface name", Foreground),
        new("SyntaxEnum", Code, "enum name", Foreground),
        new("SyntaxTypeParameter", Code, "type parameter name", Foreground),
        new("SyntaxMethod", Code, "method name", Foreground),
        new("SyntaxMember", Code, "property name", Foreground),
        new("SyntaxMember", Code, "field name", Foreground),
        new("SyntaxParameter", Code, "parameter name", Foreground)
    ];
}
