namespace WpfStudio.Core;

/// <summary>What a document with a rendered view shows: its text, both side by side, or only the rendered view. The numbers are saved.</summary>
public enum DocumentLayout { Source = 0, Split = 1, Preview = 2 }

/// <summary>How code editors look and behave. Defaults match WpfStudio before these were configurable.</summary>
public sealed record EditorSettings
{
    public const string DefaultFontFamily = "Cascadia Code, Consolas";
    public string FontFamily { get; init; } = DefaultFontFamily;
    public double FontSize { get; init; } = 13;
    /// <summary>
    /// The OpenType weight the text is drawn in: 400 is regular and 700 bold.
    /// </summary>
    public int FontWeight { get; init; } = 400;
    /// <summary>
    /// A font that draws some characters as one, such as =&gt; and !=, does so.
    /// </summary>
    public bool ShouldDrawLigatures { get; init; } = true;
    /// <summary>
    /// The height of a line in percent of what the font asks for.
    /// </summary>
    public int LineSpacingPercent { get; init; } = 100;
    /// <summary>
    /// The /// comments above C# declarations are not shown until one is asked for.
    /// </summary>
    public bool ShouldHideDocumentation { get; init; }
    public int TabSize { get; init; } = 4;
    public bool InsertSpaces { get; init; } = true;
    public bool ShowLineNumbers { get; init; } = true;
    public bool HighlightCurrentLine { get; init; } = true;
    public bool WordWrap { get; init; }
    public bool ShowWhitespace { get; init; }
    public bool ShowLineEndings { get; init; }
    public bool ShowColumnRuler { get; init; }
    public int ColumnRulerPosition { get; init; } = 120;
    public bool ShowFolding { get; init; } = true;
    /// <summary>A XAML file opened for the first time in a workspace opens split with its live preview, in the layout chosen last.</summary>
    public bool SplitEveryXamlFile { get; init; }
    public bool ScrollBelowDocument { get; init; }
    public bool CutCopyWholeLine { get; init; } = true;
    public bool EnableTextDragDrop { get; init; } = true;
    public bool HideCursorWhileTyping { get; init; }
    public bool TrimTrailingWhitespace { get; init; }
    public bool EnsureFinalNewline { get; init; }
    /// <summary>Format on save and the code cleanup profile.</summary>
    public Formatting.FormattingSettings Formatting { get; init; } = new();
    public bool AutoSave { get; init; }
    public int AutoSaveDelaySeconds { get; init; } = 2;
    /// <summary>Typing an opening bracket or quote in C# also types its closing one, and typing over that one moves past it.</summary>
    public bool AutoCloseBrackets { get; init; } = true;
    /// <summary>Backspace in a line's indentation removes a whole level, and on a line of nothing but indentation removes the line.</summary>
    public bool SmartBackspace { get; init; } = true;
    /// <summary>Pasted lines of C# and XAML are moved to the indentation of the line they are pasted on.</summary>
    public bool IndentPastedLines { get; init; } = true;
    /// <summary>A C# statement is formatted as its semicolon is typed, and a block as its closing brace is.</summary>
    public bool FormatWhileTyping { get; init; } = true;
    /// <summary>Changing the name in one tag of a XAML element changes it in the other.</summary>
    public bool LinkXamlTags { get; init; } = true;
    /// <summary>C# pasted from another file of the solution brings the usings it needs.</summary>
    public bool AddUsingsOnPaste { get; init; } = true;
    /// <summary>The message of an error or warning stands after the end of its line.</summary>
    public bool ShowProblemsInLines { get; init; }
    /// <summary>Words of comments, Markdown and the texts of XAML that no dictionary knows are underlined.</summary>
    public bool CheckSpelling { get; init; }
    /// <summary>Three slashes above a C# declaration become a documentation comment with its parameters.</summary>
    public bool FillDocumentationComments { get; init; } = true;
    public bool HighlightMatchingBrackets { get; init; } = true;
    /// <summary>Each pair of brackets has a colour by how deep it is nested.</summary>
    public bool ColourBracketPairs { get; init; } = true;
    public bool ShowIndentationGuides { get; init; } = true;
    /// <summary>With the caret in a C# name, its uses in the file are marked.</summary>
    public bool HighlightUses { get; init; } = true;
    /// <summary>Other occurrences of the selected word are marked.</summary>
    public bool HighlightOccurrences { get; init; } = true;
    /// <summary>Ctrl+Click on a name goes to its definition.</summary>
    public bool ControlClickNavigation { get; init; } = true;
    /// <summary>The completion list opens as a name is typed, not only on Ctrl+Space or after a dot.</summary>
    public bool CompleteWhileTyping { get; init; } = true;
    /// <summary>After a dot, the completion list also offers to wrap the expression before it: <c>items.foreach</c>, <c>ready.if</c>.</summary>
    public bool PostfixTemplates { get; init; } = true;
    /// <summary>A strip beside the scroll bar marks the whole file's problems, Git changes and occurrences of the selected word.</summary>
    public bool ShowMarkerBar { get; init; } = true;
    /// <summary>A bar above C# and XAML editors lists the file's types and members, or the caret's element path.</summary>
    public bool ShowNavigationBar { get; init; } = true;
    /// <summary>A click on a file in Solution Explorer shows it in a preview tab, which the next one takes over.</summary>
    public bool PreviewOnClick { get; init; }
    /// <summary>A change to project files on disk refreshes the project model without asking.</summary>
    public bool AutoRefreshProject { get; init; } = true;
    /// <summary>What a Markdown file opens in: the choice last made for one.</summary>
    public DocumentLayout MarkdownLayout { get; init; } = DocumentLayout.Split;
    /// <summary>What a .csv or .tsv file opens in. Its text is seldom what anyone came for.</summary>
    public DocumentLayout TableLayout { get; init; } = DocumentLayout.Preview;
}
