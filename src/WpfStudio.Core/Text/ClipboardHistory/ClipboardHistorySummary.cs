using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Text.ClipboardHistory;

/// <summary>How the clipboard history picker describes an entry in its list.</summary>
public static class ClipboardHistorySummary
{
    /// <summary>The longest first line the list shows before it ends in an ellipsis.</summary>
    public const int MaxFirstLine = 160;

    /// <summary>
    /// The first line that has something on it, trimmed, with tabs shown as arrows so code that starts with one is
    /// still recognisable. Text of only whitespace reads as what it is.
    /// </summary>
    public static string FirstLine(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var end = text.IndexOf('\n', start);
            if (end < 0) end = text.Length;
            var line = text.AsSpan(start, end - start).Trim();
            if (!line.IsEmpty) return Shorten(line);
            start = end + 1;
        }
        return text.Length == 0 ? "(empty)" : "(whitespace)";
    }

    private static string Shorten(ReadOnlySpan<char> line)
    {
        var builder = new StringBuilder(Math.Min(line.Length, MaxFirstLine + 1));
        foreach (var c in line)
        {
            if (builder.Length >= MaxFirstLine) return builder.Append('…').ToString();
            builder.Append(c switch { '\t' => '→', '\r' => ' ', _ when char.IsControl(c) => '·', _ => c });
        }
        return builder.ToString();
    }

    /// <summary>Lines as a reader counts them: a final line break does not start another line.</summary>
    public static int LineCount(string text)
    {
        if (text.Length == 0) return 0;
        var breaks = text.AsSpan().Count('\n');
        return text[^1] == '\n' ? breaks : breaks + 1;
    }

    /// <summary>"1 line · 12 characters", "40 lines · 1.2K characters".</summary>
    public static string Size(string text)
    {
        var lines = LineCount(text);
        return (lines == 1 ? "1 line" : $"{lines} lines") + " · " + Characters(text.Length);
    }

    private static string Characters(int count) => count switch
    {
        1 => "1 character",
        < 1000 => $"{count} characters",
        < 1_000_000 => (count / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "K characters",
        _ => (count / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M characters",
    };

    /// <summary>"just now", "3 min ago", as the local history says it.</summary>
    public static string Ago(DateTimeOffset time, DateTimeOffset now) => History.LocalHistoryText.Ago(now - time < TimeSpan.Zero ? TimeSpan.Zero : now - time);

    /// <summary>Where the entry came from: the file name, or that it is the system clipboard's text.</summary>
    public static string Source(ClipboardHistoryEntry entry) =>
        entry.IsFromClipboard ? "Clipboard" : entry.SourcePath is { Length: > 0 } path ? Path.GetFileName(path) : "";

    /// <summary>How the entry pastes when that differs from plain text.</summary>
    public static string ShapeLabel(ClipboardHistoryShape shape) => shape switch
    {
        ClipboardHistoryShape.WholeLine => "whole line",
        ClipboardHistoryShape.Rectangular => "column",
        _ => "",
    };

    /// <summary>Whether the entry's text contains <paramref name="filter"/>, ignoring case. Only the start of a huge entry is searched.</summary>
    public static bool Matches(ClipboardHistoryEntry entry, string filter, int searchLimit = 64 * 1024)
    {
        if (filter.Length == 0) return true;
        var text = entry.Text.AsSpan(0, Math.Min(entry.Text.Length, searchLimit));
        return text.Contains(filter.AsSpan(), StringComparison.OrdinalIgnoreCase)
            || (entry.SourcePath is { } path && Path.GetFileName(path).Contains(filter, StringComparison.OrdinalIgnoreCase));
    }
}
