using System.Globalization;
using System.Text;

namespace WpfStudio.Core.CodeMetrics;

/// <summary>
/// The overlay's tables as text to paste (tab-separated, names indented by level) and as CSV (RFC 4180: comma-separated,
/// fields with commas, quotes or line breaks quoted, CRLF between records). Numbers are written without grouping or a
/// culture's digits, so the file reads the same everywhere.
/// </summary>
public static class CodeMetricExport
{
    private static readonly string[] MetricColumns = ["Maintainability index", "Cyclomatic complexity", "Depth of inheritance", "Class coupling", "Lines of source", "Lines of executable code"];
    private static readonly string[] HotspotColumns = ["Name", "Kind", "Complexity", "Changes", "Last changed", "Score", "File", "Line"];

    public static string MetricsText(IEnumerable<CodeMetricNode> rows)
    {
        var text = new StringBuilder();
        text.Append(string.Join('\t', ["Name", "Kind", .. MetricColumns])).Append(Environment.NewLine);
        foreach (var row in rows)
            text.Append(string.Join('\t', [new string(' ', 2 * (int)row.Level) + row.Name, row.Kind, .. Numbers(row)])).Append(Environment.NewLine);
        return text.ToString();
    }

    public static string MetricsCsv(IEnumerable<CodeMetricNode> rows)
    {
        var csv = new StringBuilder();
        Record(csv, ["Scope", "Project", "Namespace", "Type", "Member", "Kind", .. MetricColumns, "File", "Line"]);
        foreach (var row in rows)
            Record(csv, [row.Level.ToString(), row.Ancestor(CodeMetricLevel.Project)?.Name ?? "", row.Ancestor(CodeMetricLevel.Namespace)?.Name ?? "",
                row.Ancestor(CodeMetricLevel.Type)?.Name ?? "", row.Level == CodeMetricLevel.Member ? row.Name : "", row.Kind, .. Numbers(row),
                row.HasDeclaration ? row.Path! : "", row.HasDeclaration ? Number(row.Line) : ""]);
        return csv.ToString();
    }

    public static string HotspotsText(IEnumerable<CodeMetricHotspot> rows, TimeZoneInfo zone)
    {
        var text = new StringBuilder();
        text.Append(string.Join('\t', HotspotColumns)).Append(Environment.NewLine);
        foreach (var row in rows) text.Append(string.Join('\t', Hotspot(row, zone))).Append(Environment.NewLine);
        return text.ToString();
    }

    public static string HotspotsCsv(IEnumerable<CodeMetricHotspot> rows, TimeZoneInfo zone)
    {
        var csv = new StringBuilder();
        Record(csv, HotspotColumns);
        foreach (var row in rows) Record(csv, Hotspot(row, zone));
        return csv.ToString();
    }

    /// <summary>One CSV field: quoted when it holds a comma, a quote or a line break, with quotes doubled.</summary>
    public static string Field(string value) => value.AsSpan().IndexOfAny(",\"\r\n") < 0 ? value : "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string[] Numbers(CodeMetricNode row) => [Number(row.MaintainabilityIndex), Number(row.CyclomaticComplexity),
        row.DepthOfInheritance is { } depth ? Number(depth) : "", Number(row.ClassCoupling), Number(row.SourceLines), Number(row.ExecutableLines)];

    private static string[] Hotspot(CodeMetricHotspot row, TimeZoneInfo zone) => [QualifiedName(row.Node), row.Node.Kind, Number(row.Node.CyclomaticComplexity),
        Number(row.Changes), row.LastChangedText(zone), row.Score.ToString(CultureInfo.InvariantCulture), row.Node.Path ?? "", Number(row.Node.Line)];

    /// <summary>A member with its type (<c>Order.Save()</c>), a type with its namespace.</summary>
    public static string QualifiedName(CodeMetricNode node) => node.Level == CodeMetricLevel.Member && node.Parent is { } type ? type.Name + "." + node.Name
        : node.Level == CodeMetricLevel.Type && node.Parent is { Name: not CodeMetricTree.GlobalNamespace } ns ? ns.Name + "." + node.Name : node.Name;

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Record(StringBuilder csv, IEnumerable<string> fields) => csv.Append(string.Join(',', fields.Select(Field))).Append("\r\n");
}
