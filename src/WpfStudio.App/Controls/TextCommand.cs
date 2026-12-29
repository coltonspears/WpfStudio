namespace WpfStudio.App.Controls;

/// <summary>What Edit > Lines and case, and its shortcuts, do in the code editor.</summary>
public enum TextCommand
{
    JoinLines,
    SortLines,
    SortLinesDescending,
    RemoveDuplicateLines,
    Uppercase,
    Lowercase,
    MatchingBracket,
    SelectToMatchingBracket,
    NextUse,
    PreviousUse,
}
