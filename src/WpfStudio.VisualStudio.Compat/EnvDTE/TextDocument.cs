namespace EnvDTE;

/// <summary>
/// The text of an open document.
/// </summary>
public interface TextDocument
{
    DTE DTE { get; }

    Document Parent { get; }

    TextSelection Selection { get; }

    TextPoint StartPoint { get; }

    TextPoint EndPoint { get; }

    string Language { get; set; }

    string Type { get; }

    int IndentSize { get; }

    int TabSize { get; }

    void ClearBookmarks();

    bool MarkText(string Pattern, int Flags = 0);

    bool ReplacePattern(string Pattern, string Replace, int Flags, ref TextRanges Tags);

    bool ReplaceText(string FindText, string ReplaceText, int Flags = 0);

    EditPoint CreateEditPoint(TextPoint TextPoint = null);

    void PrintOut();
}
