using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using WpfStudio.Api.Load;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Testing;

/// <summary>
/// Writes a run's results for other tools: JSON, the JUnit XML that build servers show as test results, and CSV for a
/// spreadsheet. None holds what variables resolved to or what captures took, and a test's actual value is given only
/// where it failed, so a report can be handed on without the tokens that passed through the run. A data run's row
/// values are written beside each result, with those of columns whose names look secret hidden.
/// </summary>
public static class RunReportExporter
{
    public const string JsonFormat = "wpfstudio-api-run";

    public static string ToJson(RunReport report)
    {
        var results = new JsonArray();
        foreach (var result in report.Results)
        {
            var tests = new JsonArray();
            foreach (var test in result.Tests)
            {
                var entry = new JsonObject { ["test"] = test.Description, ["passed"] = test.Passed };
                if (!test.Passed)
                {
                    entry["actual"] = test.Actual;
                    entry["message"] = test.Message;
                }
                tests.Add(entry);
            }
            var captures = new JsonArray();
            foreach (var capture in result.Captures)
            {
                var entry = new JsonObject { ["variable"] = capture.Capture.Variable.Trim(), ["captured"] = capture.Captured };
                if (!capture.Captured) entry["message"] = capture.Message;
                captures.Add(entry);
            }
            var item = new JsonObject
            {
                ["iteration"] = result.Iteration, ["name"] = result.Name, ["folder"] = result.Folder, ["method"] = result.Method, ["url"] = result.Url,
                ["outcome"] = result.Outcome.ToString().ToLowerInvariant(),
            };
            if (DataRow(report, result) is { } row)
            {
                item["row"] = row.Number;
                var values = new JsonObject();
                for (var column = 0; column < report.Data!.Columns.Count; column++) values[report.Data.Columns[column]] = report.Data.ReportValue(row, column);
                item["data"] = values;
            }
            if (result.StatusCode is { } status)
            {
                item["status"] = status;
                item["reason"] = result.ReasonPhrase;
                item["milliseconds"] = result.ElapsedMilliseconds;
                item["bytes"] = result.BodyBytes;
            }
            if (result.Error is not null) item["error"] = result.Error;
            item["tests"] = tests;
            if (captures.Count > 0) item["captures"] = captures;
            results.Add(item);
        }
        var document = new JsonObject
        {
            ["format"] = JsonFormat, ["version"] = 1,
            ["collection"] = report.Collection, ["folder"] = report.Folder, ["environment"] = report.Environment,
            ["startedAt"] = report.StartedAt.ToString("o", CultureInfo.InvariantCulture), ["durationMilliseconds"] = report.DurationMilliseconds, ["iterations"] = report.Iterations,
            ["cancelled"] = report.Cancelled, ["stoppedOnFailure"] = report.StoppedOnFailure,
            ["totals"] = new JsonObject
            {
                ["requests"] = report.Results.Count, ["passed"] = report.Passed, ["failed"] = report.Failed, ["errors"] = report.Errors, ["notRun"] = report.NotRun,
                ["tests"] = report.Tests, ["testsPassed"] = report.TestsPassed, ["testsFailed"] = report.TestsFailed,
            },
        };
        if (report.Data is { } data)
        {
            document["dataFile"] = data.Name;
            document["dataColumns"] = new JsonArray([.. data.Columns.Select(column => JsonValue.Create(column))]);
        }
        document["results"] = results;
        return document.ToJsonString(ApiJson.Readable);
    }

    /// <summary>
    /// One test suite per request sent, with a "Response" case that carries the request's time and fails when no
    /// response arrived, and a case per test.
    /// </summary>
    public static string ToJUnitXml(RunReport report)
    {
        var builder = new StringBuilder();
        using (var writer = XmlWriter.Create(builder, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true }))
        {
            writer.WriteStartElement("testsuites");
            writer.WriteAttributeString("name", Clean(report.Folder.Length > 0 ? report.Collection + " / " + report.Folder : report.Collection));
            writer.WriteAttributeString("tests", Number(report.Results.Sum(Cases)));
            writer.WriteAttributeString("failures", Number(report.TestsFailed));
            writer.WriteAttributeString("errors", Number(report.Errors));
            writer.WriteAttributeString("time", Seconds(report.DurationMilliseconds));
            writer.WriteAttributeString("timestamp", report.StartedAt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
            var id = 0;
            foreach (var result in report.Results)
            {
                var row = DataRow(report, result);
                var name = (result.Folder.Length > 0 ? result.Folder + " / " : "") + result.Name + (row is not null ? $" (row {row.Number})" : report.Iterations > 1 ? $" (iteration {result.Iteration})" : "");
                var className = Clean(string.Join('.', new[] { report.Collection }.Concat(result.Folder.Split(" / ", StringSplitOptions.RemoveEmptyEntries)).Append(result.Name).Select(part => part.Replace('.', '_'))));
                writer.WriteStartElement("testsuite");
                writer.WriteAttributeString("name", Clean(name));
                writer.WriteAttributeString("id", Number(id++));
                writer.WriteAttributeString("tests", Number(Cases(result)));
                writer.WriteAttributeString("failures", Number(result.TestsFailed));
                writer.WriteAttributeString("errors", result.Error is null ? "0" : "1");
                writer.WriteAttributeString("time", Seconds(result.ElapsedMilliseconds));
                writer.WriteStartElement("properties");
                Property(writer, "method", result.Method);
                Property(writer, "url", result.Url);
                if (result.StatusCode is { } status) Property(writer, "status", Number(status) + " " + result.ReasonPhrase);
                if (report.Environment.Length > 0) Property(writer, "environment", report.Environment);
                if (row is not null)
                {
                    Property(writer, "row", Number(row.Number));
                    for (var column = 0; column < report.Data!.Columns.Count; column++) Property(writer, "data." + report.Data.Columns[column], report.Data.ReportValue(row, column) ?? "");
                }
                writer.WriteEndElement();

                writer.WriteStartElement("testcase");
                writer.WriteAttributeString("name", "Response");
                writer.WriteAttributeString("classname", className);
                writer.WriteAttributeString("time", Seconds(result.ElapsedMilliseconds));
                if (result.Error is not null)
                {
                    writer.WriteStartElement("error");
                    writer.WriteAttributeString("message", Clean(result.Error));
                    writer.WriteAttributeString("type", "RequestNotSent");
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
                foreach (var test in result.Tests)
                {
                    writer.WriteStartElement("testcase");
                    writer.WriteAttributeString("name", Clean(test.Description));
                    writer.WriteAttributeString("classname", className);
                    writer.WriteAttributeString("time", "0");
                    if (!test.Passed)
                    {
                        writer.WriteStartElement("failure");
                        writer.WriteAttributeString("message", Clean(test.Message));
                        writer.WriteAttributeString("type", "TestFailed");
                        writer.WriteString(Clean("Actual: " + test.Actual));
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + Environment.NewLine + builder + Environment.NewLine;
    }

    /// <summary>
    /// One line per request sent, for a spreadsheet: a data run starts each line with the row and its values, a run
    /// without one with the iteration. Cells that start like a formula are written as text.
    /// </summary>
    public static string ToCsv(RunReport report)
    {
        var builder = new StringBuilder();
        var data = report.Data;
        string[] results = ["Folder", "Request", "Method", "URL", "Outcome", "Status", "Reason", "Time (ms)", "Bytes", "Tests passed", "Tests failed", "Problems"];
        string[] header = data is null ? ["Iteration", .. results] : ["Row", .. data.Columns, .. results];
        CsvLine(builder, header);
        foreach (var result in report.Results)
        {
            var row = DataRow(report, result);
            string[] first = data is null ? [Number(result.Iteration)]
                : row is null ? ["", .. data.Columns.Select(_ => "")]
                : [Number(row.Number), .. data.Columns.Select((_, column) => data.ReportValue(row, column) ?? "")];
            var problems = result.Error ?? string.Join("; ", result.Tests.Where(test => !test.Passed).Select(test => test.Description + ": " + test.Message));
            CsvLine(builder, [.. first, result.Folder, result.Name, result.Method, result.Url, result.Outcome.ToString(),
                result.StatusCode is { } status ? Number(status) : "", result.ReasonPhrase, result.StatusCode is null ? "" : result.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture),
                result.StatusCode is null ? "" : result.BodyBytes.ToString(CultureInfo.InvariantCulture), Number(result.TestsPassed), Number(result.TestsFailed), problems]);
        }
        return builder.ToString();
    }

    private static void CsvLine(StringBuilder builder, IEnumerable<string> cells) => builder.AppendJoin(',', cells.Select(ApiLoadExport.CsvCell)).Append("\r\n");

    /// <summary>The data file row a result was sent with, or null in a run without one.</summary>
    private static ApiDataRunRow? DataRow(RunReport report, RequestRunResult result) =>
        report.Data is { } data && result.DataRowIndex is { } index && index >= 0 && index < data.Rows.Count ? data.Rows[index] : null;

    private static int Cases(RequestRunResult result) => 1 + result.Tests.Count;

    private static void Property(XmlWriter writer, string name, string value)
    {
        writer.WriteStartElement("property");
        writer.WriteAttributeString("name", name);
        writer.WriteAttributeString("value", Clean(value));
        writer.WriteEndElement();
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Seconds(long milliseconds) => (milliseconds / 1000d).ToString("0.000", CultureInfo.InvariantCulture);

    // Text from a server can hold characters XML forbids, which would make the whole report unreadable to a build server.
    private static string Clean(string text)
    {
        if (text.All(XmlConvert.IsXmlChar)) return text;
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i])) builder.Append(text[i]);
            else if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i])) builder.Append(text[i]).Append(text[++i]);
            else builder.Append('?');
        }
        return builder.ToString();
    }
}
