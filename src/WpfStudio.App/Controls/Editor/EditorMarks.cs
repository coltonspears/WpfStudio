using ICSharpCode.AvalonEdit.Document;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Controls.Editor;

/// <summary>What a mark beside the scroll bar stands for, in the order they are drawn: the last one is on top.</summary>
public enum EditorMarkKind { Added, Modified, Deleted, Occurrence, Bookmark, Info, Warning, Error }

/// <summary>A place in the file worth seeing without scrolling to it. <paramref name="Offset"/> is where a click puts the caret.</summary>
public sealed record EditorMark(EditorMarkKind Kind, int FirstLine, int LastLine, int Offset, string Text)
{
    /// <summary>Git changes run along the left edge; everything else is a short bar beside them.</summary>
    public bool IsChange => Kind is EditorMarkKind.Added or EditorMarkKind.Modified or EditorMarkKind.Deleted;
}

internal static class EditorMarks
{
    /// <summary>One mark for each line with a problem, for its most severe one.</summary>
    public static IEnumerable<EditorMark> Problems(IEnumerable<WorkspaceDiagnostic> diagnostics, int textLength, Func<int, int> lineAt) =>
        diagnostics.Where(diagnostic => diagnostic.Start >= 0 && diagnostic.Start <= textLength)
            .GroupBy(diagnostic => lineAt(diagnostic.Start)).Select(line =>
            {
                var ordered = line.OrderByDescending(KindOf).ThenBy(diagnostic => diagnostic.Start).ToArray();
                var text = $"Line {line.Key}: " + string.Join("\n", ordered.Select(diagnostic => diagnostic.Message).Distinct().Take(3));
                return new EditorMark(KindOf(ordered[0]), line.Key, line.Key, ordered[0].Start, text);
            });

    private static EditorMarkKind KindOf(WorkspaceDiagnostic diagnostic) => diagnostic.Severity switch { "Error" => EditorMarkKind.Error, "Warning" => EditorMarkKind.Warning, _ => EditorMarkKind.Info };

    public static EditorMark Occurrence(DocumentLine line, int offset, TextDocument document) =>
        new(EditorMarkKind.Occurrence, line.LineNumber, line.LineNumber, offset, $"Line {line.LineNumber}: {document.GetText(line.Offset, Math.Min(line.Length, 400)).Trim()}");

    /// <summary>One mark for each bookmarked line that the document still has.</summary>
    public static IEnumerable<EditorMark> Bookmarks(IReadOnlyList<int> lines, TextDocument document) => lines.Where(line => line >= 1 && line <= document.LineCount).Select(line =>
    {
        var text = document.GetLineByNumber(line);
        return new EditorMark(EditorMarkKind.Bookmark, line, line, text.Offset, $"Bookmark, line {line}: {document.GetText(text.Offset, Math.Min(text.Length, 400)).Trim()}");
    });

    public static IEnumerable<EditorMark> Changes(IEnumerable<LineChange> changes, int lineCount, Func<int, int> offsetOf) => changes.Select(change =>
    {
        int first = Math.Clamp(change.StartLine, 1, lineCount), last = Math.Clamp(change.StartLine + Math.Max(1, change.LineCount) - 1, first, lineCount);
        var (kind, verb) = change.Kind switch
        {
            LineChangeKind.Added => (EditorMarkKind.Added, "Added"),
            LineChangeKind.Deleted => (EditorMarkKind.Deleted, "Lines removed"),
            _ => (EditorMarkKind.Modified, "Changed")
        };
        var place = kind == EditorMarkKind.Deleted ? $" at line {first}" : first == last ? $" line {first}" : $" lines {first} to {last}";
        return new EditorMark(kind, first, last, offsetOf(first), verb + place + " since the last commit");
    });
}
