using System.Globalization;
using System.Net;
using System.Text;
using System.Xml;

namespace WpfStudio.Workspace.Coverage;

/// <summary>
/// Writes a result as Cobertura XML, which other tools and CI services read, and as a small HTML page that needs nothing beside it. The XML
/// is also how a result is kept between sessions, so it reads back to the same result.
/// </summary>
public static class CoverageExport
{
    public static void WriteCobertura(CoverageResult result, Stream stream)
    {
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), CloseOutput = false });
        writer.WriteStartDocument();
        writer.WriteStartElement("coverage");
        Rates(writer, result.Counts);
        writer.WriteAttributeString("lines-covered", Number(result.Counts.Covered));
        writer.WriteAttributeString("lines-valid", Number(result.Counts.Coverable));
        writer.WriteAttributeString("branches-covered", Number(result.Counts.CoveredBranches));
        writer.WriteAttributeString("branches-valid", Number(result.Counts.Branches));
        writer.WriteAttributeString("complexity", "0");
        writer.WriteAttributeString("version", "1.9");
        writer.WriteAttributeString("timestamp", Number(result.RanAt.ToUnixTimeSeconds()));
        // Every file name is absolute, so there is no source to be relative to.
        writer.WriteStartElement("sources");
        writer.WriteEndElement();
        writer.WriteStartElement("packages");
        foreach (var assembly in result.Assemblies)
        {
            writer.WriteStartElement("package");
            writer.WriteAttributeString("name", assembly.Name);
            Rates(writer, assembly.Counts);
            writer.WriteAttributeString("complexity", "0");
            writer.WriteStartElement("classes");
            foreach (var type in assembly.Types)
                foreach (var part in type.Parts)
                {
                    writer.WriteStartElement("class");
                    // Nested types after a slash, as coverlet writes them, so that reading this again tells them from a namespace.
                    writer.WriteAttributeString("name", (type.Namespace.Length == 0 ? "" : type.Namespace + ".") + NestWithSlash(type.Name));
                    writer.WriteAttributeString("filename", part.Path);
                    Rates(writer, CoverageCounts.Of(part.Lines));
                    writer.WriteAttributeString("complexity", "0");
                    writer.WriteStartElement("methods");
                    foreach (var method in type.Methods.Where(method => string.Equals(method.Path, part.Path, StringComparison.OrdinalIgnoreCase)))
                    {
                        writer.WriteStartElement("method");
                        writer.WriteAttributeString("name", method.Name);
                        writer.WriteAttributeString("signature", method.Signature);
                        Rates(writer, method.Counts);
                        writer.WriteAttributeString("complexity", "0");
                        Lines(writer, method.Lines);
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                    Lines(writer, part.Lines);
                    writer.WriteEndElement();
                }
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    /// <summary>A page with the totals and a row for each type, with no script, style sheet or image beside it.</summary>
    public static void WriteHtml(CoverageResult result, TextWriter writer, string title)
    {
        writer.Write("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\" />\n<title>");
        writer.Write(Encode(title));
        writer.Write("</title>\n<style>\n");
        writer.Write("body{font:14px/1.45 'Segoe UI',system-ui,sans-serif;margin:24px;color:#1f2328;background:#fff}h1{font-size:20px;margin:0 0 4px}");
        writer.Write("p.meta{color:#59636e;margin:0 0 18px}table{border-collapse:collapse;width:100%;margin:0 0 24px}th,td{text-align:left;padding:4px 8px;border-bottom:1px solid #e6e8eb}");
        writer.Write("th{font-weight:600;color:#59636e}td.n{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}tr.assembly td{font-weight:600;background:#f6f8fa}");
        writer.Write(".bar{display:inline-block;width:120px;height:8px;background:#f0c2c2;border-radius:4px;overflow:hidden;vertical-align:middle}.bar span{display:block;height:100%;background:#2da44e}");
        writer.Write("\n</style>\n</head>\n<body>\n<h1>");
        writer.Write(Encode(title));
        writer.Write("</h1>\n<p class=\"meta\">");
        var counts = result.Counts;
        writer.Write(Encode($"{CoverageCounts.Format(counts.Percent)} of lines covered ({counts.Covered:N0} of {counts.Coverable:N0})"));
        if (counts.BranchPercent is { } branches) writer.Write(Encode($" · {CoverageCounts.Format(branches)} of branches ({counts.CoveredBranches:N0} of {counts.Branches:N0})"));
        writer.Write(Encode($" · {result.Collector} · {result.RanAt.ToLocalTime():yyyy-MM-dd HH:mm}"));
        writer.Write("</p>\n<table>\n<thead><tr><th>Assembly and type</th><th>Lines</th><th class=\"n\">Covered</th><th class=\"n\">Not covered</th><th class=\"n\">Branches</th></tr></thead>\n<tbody>\n");
        foreach (var assembly in result.Assemblies)
        {
            Row(writer, "assembly", assembly.Name, assembly.Counts);
            foreach (var type in assembly.Types) Row(writer, "", type.FullName, type.Counts);
        }
        writer.Write("</tbody>\n</table>\n</body>\n</html>\n");
    }

    private static void Row(TextWriter writer, string kind, string name, CoverageCounts counts)
    {
        writer.Write(kind.Length == 0 ? "<tr>" : $"<tr class=\"{kind}\">");
        writer.Write("<td>");
        writer.Write(Encode(name));
        writer.Write("</td>");
        var width = Math.Round(counts.Percent, 1).ToString("0.#", CultureInfo.InvariantCulture);
        writer.Write($"<td><span class=\"bar\"><span style=\"width:{width}%\"></span></span></td>");
        writer.Write($"<td class=\"n\">{Encode(CoverageCounts.Format(counts.Percent))} ({counts.Covered:N0}/{counts.Coverable:N0})</td>");
        writer.Write($"<td class=\"n\">{counts.Uncovered:N0}</td>");
        writer.Write($"<td class=\"n\">{(counts.BranchPercent is { } branch ? Encode($"{CoverageCounts.Format(branch)} ({counts.CoveredBranches:N0}/{counts.Branches:N0})") : "")}</td>");
        writer.Write("</tr>\n");
    }

    private static void Rates(XmlWriter writer, CoverageCounts counts)
    {
        writer.WriteAttributeString("line-rate", Rate(counts.Covered, counts.Coverable));
        writer.WriteAttributeString("branch-rate", Rate(counts.CoveredBranches, counts.Branches));
    }

    private static void Lines(XmlWriter writer, IReadOnlyList<CoverageLine> lines)
    {
        writer.WriteStartElement("lines");
        foreach (var line in lines)
        {
            writer.WriteStartElement("line");
            writer.WriteAttributeString("number", Number(line.Number));
            writer.WriteAttributeString("hits", Number(line.Hits));
            writer.WriteAttributeString("branch", line.Branches > 0 ? "True" : "False");
            if (line.Branches > 0)
                writer.WriteAttributeString("condition-coverage", $"{CoverageCounts.Format(100.0 * line.CoveredBranches / line.Branches)} ({Number(line.CoveredBranches)}/{Number(line.Branches)})");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static string NestWithSlash(string name)
    {
        var nested = new StringBuilder(name.Length);
        int depth = 0;
        foreach (char c in name)
        {
            if (c == '<') depth++; else if (c == '>') depth = Math.Max(0, depth - 1);
            nested.Append(c == '.' && depth == 0 ? '/' : c);
        }
        return nested.ToString();
    }

    private static string Rate(int part, int whole) => whole == 0 ? "1" : ((double)part / whole).ToString("0.####", CultureInfo.InvariantCulture);
    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
