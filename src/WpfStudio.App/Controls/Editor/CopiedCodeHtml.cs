using System.Globalization;
using System.Net;
using System.Text;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Services;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Copied code as HTML, for a mail or a document. It has the colours of the light theme whatever the editor shows: the page it is
/// pasted on is white.
/// </summary>
internal static class CopiedCodeHtml
{
    public static string Write(TextDocument document, IHighlighter? highlighter, SemanticColorizer semantic, IEnumerable<ISegment> segments, FontFamily font, int tabSize)
    {
        var html = new StringBuilder();
        html.Append("<div style=\"font-family:'").Append(WebUtility.HtmlEncode(font.Source)).Append("',Consolas,monospace;font-size:10pt;color:")
            .Append(Css("TextBrush")).Append("\">");
        var isFirst = true;
        foreach (var segment in segments)
        {
            var line = document.GetLineByOffset(segment.Offset);
            while (line is not null && (line.Offset < segment.EndOffset || line.Offset <= segment.Offset))
            {
                if (!isFirst) html.Append("<br>");
                isFirst = false;
                WriteLine(html, document, line, Math.Max(line.Offset, segment.Offset), Math.Min(line.EndOffset, segment.EndOffset), highlighter, semantic, tabSize);
                line = line.NextLine;
            }
        }
        return html.Append("</div>").ToString();
    }

    private static void WriteLine(StringBuilder html, TextDocument document, DocumentLine line, int start, int end, IHighlighter? highlighter, SemanticColorizer semantic, int tabSize)
    {
        if (end <= start) return;
        // The colour of each character; the later one wins, as it does on the screen.
        var colours = new string?[end - start];
        void Paint(int from, int to, string? colour)
        {
            for (var at = Math.Max(from, start); at < Math.Min(to, end); at++) colours[at - start] = colour;
        }
        if (highlighter is not null)
        {
            foreach (var section in highlighter.HighlightLine(line.LineNumber).Sections)
                if (section.Color.Foreground is { } brush) Paint(section.Offset, section.Offset + section.Length, brush.ToString());
        }
        foreach (var (from, to, colour) in semantic.Between(start, end)) Paint(from, to, colour);

        var text = document.GetText(start, end - start);
        var column = 0;
        for (var at = 0; at < text.Length;)
        {
            var next = at + 1;
            while (next < text.Length && colours[next] == colours[at]) next++;
            var css = colours[at] is { } key && key != "TextBrush" ? Css(key) : null;
            if (css is not null) html.Append("<span style=\"color:").Append(css).Append("\">");
            for (; at < next; at++) column += Append(html, text, at, column, tabSize);
            if (css is not null) html.Append("</span>");
        }
    }

    /// <summary>Writes one character and tells how many columns it takes. Spaces a page would run together are kept apart.</summary>
    private static int Append(StringBuilder html, string text, int at, int column, int tabSize)
    {
        switch (text[at])
        {
            case '\t':
                var width = tabSize - column % tabSize;
                html.Insert(html.Length, "&nbsp;", width);
                return width;
            case ' ' when at == 0 || at == text.Length - 1 || text[at - 1] is ' ' or '\t':
                html.Append("&nbsp;");
                return 1;
            case '<':
                html.Append("&lt;");
                return 1;
            case '>':
                html.Append("&gt;");
                return 1;
            case '&':
                html.Append("&amp;");
                return 1;
            default:
                html.Append(text[at]);
                return 1;
        }
    }

    private static string? Css(string key) => Palette.Light.Colors.TryGetValue(key, out var colour)
        ? string.Create(CultureInfo.InvariantCulture, $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}")
        : null;
}
