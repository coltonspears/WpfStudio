using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Contract;

/// <summary>
/// Writes a check for people and for other tools: Markdown to read or paste into a review, and JSON. Both hold what the report
/// holds and nothing more: the addresses as saved, and findings with the request's credentials already taken out.
/// </summary>
public static class ApiContractExport
{
    public const string JsonFormat = "wpfstudio-api-contract";

    public static string ToJson(ApiContractReport report)
    {
        var results = new JsonArray();
        foreach (var result in report.Results)
        {
            var findings = new JsonArray();
            foreach (var finding in result.Findings)
                findings.Add(new JsonObject
                {
                    ["path"] = finding.Path, ["rule"] = finding.Rule, ["expected"] = finding.Expected, ["actual"] = finding.Actual,
                    ["severity"] = finding.Severity.ToString().ToLowerInvariant(),
                });
            var item = new JsonObject
            {
                ["name"] = result.Name, ["folder"] = result.Folder, ["method"] = result.Method, ["url"] = result.Url,
                ["outcome"] = Outcome(result.Outcome),
            };
            if (result.Operation is { } operation) item["operation"] = Operation(operation);
            if (result.StatusCode is { } status) item["status"] = status;
            if (result.ReceivedAt is { } received) item["receivedAt"] = received.ToString("o", CultureInfo.InvariantCulture);
            if (result.NotChecked is not null) item["notChecked"] = result.NotChecked;
            item["findings"] = findings;
            if (result.FindingsOmitted > 0) item["findingsOmitted"] = result.FindingsOmitted;
            results.Add(item);
        }
        var notCalled = new JsonArray();
        foreach (var operation in report.NotCalled) notCalled.Add(Operation(operation));
        var problems = new JsonArray();
        foreach (var problem in report.Problems) problems.Add(problem);
        var document = new JsonObject
        {
            ["format"] = JsonFormat, ["version"] = 1,
            ["collection"] = report.Collection, ["description"] = report.Description, ["descriptionVersion"] = report.DescriptionVersion,
            ["mode"] = report.Mode == ApiContractSourceMode.Send ? "send" : "history", ["environment"] = report.Environment,
            ["startedAt"] = report.StartedAt.ToString("o", CultureInfo.InvariantCulture), ["durationMilliseconds"] = report.DurationMilliseconds, ["cancelled"] = report.Cancelled,
            ["totals"] = new JsonObject
            {
                ["requests"] = report.Results.Count, ["passed"] = report.Passed, ["warnings"] = report.WithWarnings, ["failed"] = report.Failed, ["notChecked"] = report.NotChecked,
                ["operations"] = report.Operations, ["notCalled"] = report.NotCalled.Count,
            },
            ["results"] = results, ["notCalled"] = notCalled, ["problems"] = problems,
        };
        return document.ToJsonString(ApiJson.Readable);
    }

    public static string ToMarkdown(ApiContractReport report)
    {
        var text = new StringBuilder();
        text.Append("# ").Append(Inline(report.Collection)).Append(" against ").AppendLine(Inline(report.Description));
        text.AppendLine();
        text.Append("- Description: ").Append(Inline(report.Description));
        if (report.DescriptionVersion.Length > 0) text.Append(" (").Append(Inline(report.DescriptionVersion)).Append(')');
        text.AppendLine();
        text.Append("- Responses: ").AppendLine(report.Mode == ApiContractSourceMode.Send ? "sent now" : "latest in the history");
        if (report.Environment.Length > 0) text.Append("- Environment: ").AppendLine(Inline(report.Environment));
        text.Append("- Checked: ").AppendLine(report.StartedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        text.Append("- Result: ").AppendLine(Inline(report.Summary));
        if (report.Cancelled) text.AppendLine("- The check was cancelled before every request was looked at.");
        text.AppendLine();

        if (report.Problems.Count > 0)
        {
            text.AppendLine("## Problems in the description").AppendLine();
            foreach (var problem in report.Problems) text.Append("- ").AppendLine(Inline(problem));
            text.AppendLine();
        }

        text.AppendLine("## Requests").AppendLine();
        text.AppendLine("| Request | Operation | Status | Result | Findings |");
        text.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var result in report.Results)
        {
            var name = (result.Folder.Length > 0 ? result.Folder + " / " : "") + result.Name;
            text.Append("| ").Append(Cell(name))
                .Append(" | ").Append(Cell(result.Operation?.Label ?? "none"))
                .Append(" | ").Append(result.StatusCode is { } status ? status.ToString(CultureInfo.InvariantCulture) : "")
                .Append(" | ").Append(OutcomeText(result.Outcome))
                .Append(" | ").Append(result.FindingCount.ToString(CultureInfo.InvariantCulture))
                .AppendLine(" |");
        }
        text.AppendLine();

        foreach (var result in report.Results.Where(result => result.FindingCount > 0 || result.NotChecked is not null))
        {
            text.Append("### ").Append(Inline(result.Method)).Append(' ').AppendLine(Inline(result.Name)).AppendLine();
            if (result.NotChecked is not null) text.AppendLine(Inline(result.NotChecked)).AppendLine();
            if (result.Findings.Count == 0) continue;
            text.AppendLine("| Path | Rule | Expected | Actual | Severity |");
            text.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (var finding in result.Findings)
                text.Append("| ").Append(Cell(finding.Where)).Append(" | ").Append(Cell(finding.Rule)).Append(" | ").Append(Cell(finding.Expected))
                    .Append(" | ").Append(Cell(finding.Actual)).Append(" | ").Append(finding.Severity == ApiContractSeverity.Error ? "error" : "warning").AppendLine(" |");
            if (result.FindingsOmitted > 0) text.AppendLine().Append(result.FindingsOmitted.ToString(CultureInfo.InvariantCulture)).AppendLine(" more findings are not listed.");
            text.AppendLine();
        }

        text.AppendLine("## Not called").AppendLine();
        if (report.NotCalled.Count == 0) text.AppendLine("Every documented operation is called by a request.");
        foreach (var operation in report.NotCalled)
        {
            text.Append("- `").Append(operation.Label.Replace('`', '\'')).Append('`');
            if (!string.IsNullOrWhiteSpace(operation.Summary)) text.Append(": ").Append(Inline(operation.Summary));
            if (operation.Deprecated) text.Append(" (deprecated)");
            text.AppendLine();
        }
        return text.ToString();
    }

    private static JsonObject Operation(ApiContractOperationInfo operation)
    {
        var item = new JsonObject { ["method"] = operation.Method, ["path"] = operation.Path };
        if (operation.OperationId is not null) item["operationId"] = operation.OperationId;
        if (operation.Summary is not null) item["summary"] = operation.Summary;
        if (operation.Deprecated) item["deprecated"] = true;
        return item;
    }

    private static string Outcome(ApiContractOutcome outcome) => outcome switch
    {
        ApiContractOutcome.Passed => "passed",
        ApiContractOutcome.Warning => "warning",
        ApiContractOutcome.Failed => "failed",
        _ => "not_checked",
    };

    /// <summary>"Passed", "Warnings", "Failed" or "Not checked".</summary>
    public static string OutcomeText(ApiContractOutcome outcome) => outcome switch
    {
        ApiContractOutcome.Passed => "Passed",
        ApiContractOutcome.Warning => "Warnings",
        ApiContractOutcome.Failed => "Failed",
        _ => "Not checked",
    };

    // Text from a server or a description goes into a table cell: one line, and no pipe that would start a new cell.
    private static string Cell(string text) => Inline(text).Replace("|", "\\|", StringComparison.Ordinal);

    private static string Inline(string text) => text.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ');
}
