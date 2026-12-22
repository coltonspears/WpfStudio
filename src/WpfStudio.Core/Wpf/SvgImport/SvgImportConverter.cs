using System.Text;

namespace WpfStudio.Core.Wpf.SvgImport;

/// <summary>One conversion: the XAML, or why there is none, and what the importer should tell the user.</summary>
public sealed record SvgImportConversion(string Xaml, string? Error, string Summary, IReadOnlyList<string> Notes, string? PathDataUnavailableReason, string? ForegroundUnavailableReason)
{
    public bool Succeeded => Error is null;
}

/// <summary>
/// SVG to XAML for icons and illustrations: <see cref="SvgImportReader"/> reads, <see cref="SvgImportXamlWriter"/> writes.
/// Pure text in, text out, so the importer runs it off the UI thread and the tests run it anywhere.
/// </summary>
public static class SvgImportConverter
{
    public const string PresentationNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static SvgImportConversion Convert(string svg, SvgImportSettings settings, CancellationToken token = default)
    {
        SvgImportPicture picture;
        try
        {
            picture = SvgImportReader.Read(svg, token);
        }
        catch (InvalidDataException ex)
        {
            return new("", ex.Message, "", [], null, null);
        }
        return Write(picture, settings, token);
    }

    /// <summary>Writes an already read picture, so changing an option does not read the SVG again.</summary>
    public static SvgImportConversion Write(SvgImportPicture picture, SvgImportSettings settings, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(settings);
        string? error = settings.Output == SvgImportOutput.PathData && picture.PathDataUnavailableReason is { } reason
            ? $"Path data only holds one fill and no stroke, and this picture cannot be written that way: {reason}."
            : settings.Output != SvgImportOutput.Viewbox && ResourceKeyProblem(settings.ResourceKey) is { } keyProblem ? keyProblem
            : null;
        var xaml = error is null ? SvgImportXamlWriter.Write(picture, settings, token) : "";
        return new(xaml, error, picture.Report.Summary, picture.Report.Notes, picture.PathDataUnavailableReason, picture.ForegroundUnavailableReason);
    }

    // ------------------------------------------------------------------ Resource keys

    /// <summary>Why <paramref name="key"/> is not a good resource key, or null. Keys here are names: no markup, no spaces.</summary>
    public static string? ResourceKeyProblem(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "Type a resource key.";
        if (!(char.IsLetter(key[0]) || key[0] == '_')) return "A resource key starts with a letter or an underscore.";
        foreach (var c in key)
            if (!(char.IsLetterOrDigit(c) || c is '_' or '.' or '-'))
                return c == ' ' ? "A resource key cannot hold spaces." : $"A resource key cannot hold '{c}': use letters, digits, '_', '.' or '-'.";
        return null;
    }

    /// <summary>A key made from a file name: "arrow-left 2.svg" becomes "ArrowLeft2"; a name that starts with a digit gets "Icon" in front.</summary>
    public static string ResourceKeyFromFileName(string? fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName ?? "");
        var builder = new StringBuilder(name.Length);
        bool upper = true;
        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c))
            {
                upper = true;
                continue;
            }
            builder.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        if (builder.Length == 0) return "Icon";
        if (!char.IsLetter(builder[0])) builder.Insert(0, "Icon");
        return builder.ToString();
    }

    // ------------------------------------------------------------------ Recognising SVG text

    /// <summary>
    /// True when <paramref name="text"/> starts like an SVG document: <c>&lt;svg</c>, or an XML declaration, comments and a
    /// DOCTYPE followed by an svg root. Only the start is looked at, so a large clipboard costs nothing.
    /// </summary>
    public static bool LooksLikeSvg(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var span = text.AsSpan(0, Math.Min(text.Length, 64 * 1024)).TrimStart('\uFEFF');
        while (true)
        {
            span = span.TrimStart();
            if (span.StartsWith("<?"))
            {
                int end = span.IndexOf("?>");
                if (end < 0) return false;
                span = span[(end + 2)..];
            }
            else if (span.StartsWith("<!--"))
            {
                int end = span.IndexOf("-->");
                if (end < 0) return false;
                span = span[(end + 3)..];
            }
            else if (span.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase))
            {
                int subset = span.IndexOf('['), close = span.IndexOf('>');
                if (close < 0) return false;
                if (subset >= 0 && subset < close)
                {
                    int subsetEnd = span.IndexOf("]>");
                    if (subsetEnd < 0) return false;
                    close = subsetEnd + 1;
                }
                span = span[(close + 1)..];
            }
            else
                return span.StartsWith("<svg") && span.Length > 4 && (char.IsWhiteSpace(span[4]) || span[4] is '>' or '/')
                    || span.StartsWith("<svg:svg");
        }
    }

    // ------------------------------------------------------------------ Placing the XAML

    /// <summary>A resource dictionary file holding <paramref name="xaml"/> (a keyed resource from <see cref="Convert"/>).</summary>
    public static string ResourceDictionary(string xaml, string newLine = "\r\n") =>
        string.Join(newLine,
        [
            $"<ResourceDictionary xmlns=\"{PresentationNamespace}\"",
            $"                    xmlns:x=\"{XamlNamespace}\">",
            Indent(xaml, "  ", newLine, indentFirstLine: true),
            "</ResourceDictionary>",
            "",
        ]);

    /// <summary>
    /// <paramref name="xaml"/> with each line after the first indented by <paramref name="indentation"/> (the caret line's own
    /// indentation, when inserting at the caret) and its line breaks made <paramref name="newLine"/>.
    /// </summary>
    public static string Indent(string xaml, string indentation, string newLine, bool indentFirstLine = false)
    {
        var lines = xaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var builder = new StringBuilder(xaml.Length + lines.Length * (indentation.Length + 1));
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) builder.Append(newLine);
            if ((i > 0 || indentFirstLine) && lines[i].Length > 0) builder.Append(indentation);
            builder.Append(lines[i]);
        }
        return builder.ToString();
    }

    /// <summary>The leading spaces and tabs of the line holding <paramref name="offset"/>.</summary>
    public static string LineIndentation(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int start = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        int end = start;
        while (end < text.Length && text[end] is ' ' or '\t') end++;
        return text[start..end];
    }
}
