using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>A collection of the API client, and where it was imported from: an OpenAPI file or address, or null.</summary>
public sealed record ApiContractToolCollection(string Id, string Name, string? ImportSource);

/// <summary>What to check.</summary>
/// <param name="DescriptionPath">A full path under the folder of the open solution, already checked; null for the description the collection was imported from.</param>
/// <param name="Send">Send each request now rather than read its latest response from the history.</param>
/// <param name="IncludeUnsafe">Also send requests whose method can change data on their server.</param>
/// <param name="Environment">The environment by name; null for the API client's active one, empty for none.</param>
public sealed record ApiContractToolQuery(string CollectionId, string? DescriptionPath, bool Send, bool IncludeUnsafe, string? Environment);

public enum ApiContractToolMode { History, Send }

public enum ApiContractToolOutcome { Passed, Warning, Failed, NotChecked }

public enum ApiContractToolSeverity { Error, Warning }

/// <summary>One way a response differs from its description, with the request's credentials already taken out.</summary>
public sealed record ApiContractToolFinding(string Path, string Rule, string Expected, string Actual, ApiContractToolSeverity Severity);

/// <summary>How one saved request fared. <paramref name="Url"/> is as saved, with its {{variables}}.</summary>
/// <param name="FindingsOmitted">Findings the check counted past its own cap but did not keep.</param>
public sealed record ApiContractToolRequest(string Id, string Name, string Folder, string Method, string Url, ApiContractToolOutcome Outcome, string? Operation, int? Status,
    IReadOnlyList<ApiContractToolFinding> Findings, int FindingsOmitted, string? NotChecked);

public sealed record ApiContractToolOperation(string Method, string Path, string? OperationId, string? Summary, bool Deprecated);

/// <summary>A whole check, as the host ran it.</summary>
public sealed record ApiContractToolRun(string Collection, string Description, string DescriptionVersion, string Environment, bool Cancelled,
    IReadOnlyList<ApiContractToolRequest> Requests, IReadOnlyList<ApiContractToolOperation> NotCalled, int Operations, IReadOnlyList<string> Problems);

/// <summary>The API client's contract check. Every member may be called from any thread.</summary>
public interface IApiContractToolHost
{
    Task<IReadOnlyList<ApiContractToolCollection>> GetCollectionsAsync(CancellationToken cancellationToken);

    /// <summary>Runs the check as the API client's form does. Nothing is stored: not the responses, not what captures take.</summary>
    /// <exception cref="InvalidOperationException">The collection, environment or description cannot be used; the message says why.</exception>
    Task<ApiContractToolRun> CheckAsync(ApiContractToolQuery query, IProgress<StudioProgress> progress, CancellationToken cancellationToken);
}

public sealed record ApiContractToolFindingRow(string Path, string Rule, string Expected, string Actual, ApiContractToolSeverity Severity);

/// <param name="FindingsNotListed">Findings past maxFindingsPerRequest, counted but not listed.</param>
public sealed record ApiContractToolRequestRow(string Id, string Name, string Method, string Url, ApiContractToolOutcome Outcome, string? Folder = null, string? Operation = null,
    int? Status = null, IReadOnlyList<ApiContractToolFindingRow>? Findings = null, int? FindingsNotListed = null, string? NotChecked = null);

public sealed record ApiContractToolOperationRow(string Method, string Path, string? OperationId = null, string? Summary = null, bool? Deprecated = null);

/// <summary>Counts over every request and operation, whatever the lists show.</summary>
public sealed record ApiContractToolTotals(int Requests, int Passed, int Warnings, int Failed, int NotChecked, int Operations, int NotCalled);

public sealed record ApiContractToolReport(string Collection, string Description, string DescriptionVersion, ApiContractToolMode Mode, ApiContractToolTotals Totals,
    IReadOnlyList<ApiContractToolRequestRow> Requests, IReadOnlyList<ApiContractToolOperationRow> NotCalled,
    string? Environment = null, bool? Cancelled = null, IReadOnlyList<string>? Problems = null, string? Note = null);

/// <summary>
/// Checking a collection of the API client against its OpenAPI description. At the Read level the tool reads the history only and is
/// marked as reading; once the user lets agents control WpfStudio it is offered in its sending form, marked as api_send is.
/// </summary>
public sealed class ApiContractToolProvider(IApiContractToolHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "api-contract";
    public string Title => "API contract check";
    public string Summary => "Check the API client's saved requests against an OpenAPI description: undocumented statuses, content types, headers and bodies that do not fit the schema, and operations no request calls.";

    public string Instructions =>
        """
        api_contract_check holds a collection of the API client against an OpenAPI 3.0 or 3.1 description. Each saved request is matched to its documented operation by method and path; its latest response in the history (mode history, which sends nothing) or a response it gets now (mode send) is checked for a documented status, content type and required headers, and a JSON body that fits the schema. Findings give a JSON pointer, the rule, what was expected and what came; notCalled lists the documented operations no request calls. The description is the file the collection was imported from, or one under the solution folder; nothing is fetched from an address. Sending needs the Control level, and requests other than GET, HEAD and OPTIONS are sent only with includeUnsafe, which also needs Start programs.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options)
    {
        var tools = new ApiContractTools(host, studio, options);
        return StudioMcpTools.FromObject(options.Allows(McpAccess.Control) ? new ApiContractSendingTools(tools) : new ApiContractReadingTools(tools));
    }
}

/// <summary>The tool at the Read level: it reads the history only, so it is marked as reading.</summary>
internal sealed class ApiContractReadingTools(ApiContractTools tools)
{
    [McpServerTool(Name = "api_contract_check", Title = "Check API responses against OpenAPI", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description(ApiContractTools.Description + " At the level the user allows now, only mode history is accepted: sending needs the user to let agents control WpfStudio.")]
    public Task<ApiContractToolReport> Check(
        [Description(ApiContractTools.CollectionText)] string collection,
        [Description(ApiContractTools.DescriptionText)] string? description = null,
        [Description(ApiContractTools.ModeText)] ApiContractToolMode mode = ApiContractToolMode.History,
        [Description(ApiContractTools.EnvironmentText)] string? environment = null,
        [Description(ApiContractTools.UnsafeText)] bool includeUnsafe = false,
        [Description(ApiContractTools.ProblemsText)] bool problemsOnly = false,
        [Description(ApiContractTools.RequestsText)] int maxRequests = ApiContractTools.DefaultRequests,
        [Description(ApiContractTools.FindingsText)] int maxFindingsPerRequest = ApiContractTools.DefaultFindings,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default) =>
        tools.CheckAsync(collection, description, mode, environment, includeUnsafe, problemsOnly, maxRequests, maxFindingsPerRequest, progress, cancellationToken);
}

/// <summary>The tool at the Control level, which may send: marked as api_send is.</summary>
internal sealed class ApiContractSendingTools(ApiContractTools tools)
{
    [McpServerTool(Name = "api_contract_check", Title = "Check API responses against OpenAPI", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description(ApiContractTools.Description + " Mode send sends each GET, HEAD and OPTIONS request now; other methods can change data on their server and are sent only with includeUnsafe, which needs the user to have turned on Start programs as well.")]
    public Task<ApiContractToolReport> Check(
        [Description(ApiContractTools.CollectionText)] string collection,
        [Description(ApiContractTools.DescriptionText)] string? description = null,
        [Description(ApiContractTools.ModeText)] ApiContractToolMode mode = ApiContractToolMode.History,
        [Description(ApiContractTools.EnvironmentText)] string? environment = null,
        [Description(ApiContractTools.UnsafeText)] bool includeUnsafe = false,
        [Description(ApiContractTools.ProblemsText)] bool problemsOnly = false,
        [Description(ApiContractTools.RequestsText)] int maxRequests = ApiContractTools.DefaultRequests,
        [Description(ApiContractTools.FindingsText)] int maxFindingsPerRequest = ApiContractTools.DefaultFindings,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default) =>
        tools.CheckAsync(collection, description, mode, environment, includeUnsafe, problemsOnly, maxRequests, maxFindingsPerRequest, progress, cancellationToken);
}

internal sealed class ApiContractTools(IApiContractToolHost host, IStudioHost studio, StudioMcpOptions options)
{
    internal const string Description =
        "Checks a collection of the IDE's API client against an OpenAPI 3.0 or 3.1 description. Each saved request is matched to its documented operation; its response is checked for a documented status (or default), a content type the status documents, the headers marked required, and a JSON body that fits the schema. Returns each request's outcome with its findings (JSON pointer, rule, expected, actual, severity), the documented operations no request calls, and totals. Mode history (the default) reads each request's latest response in the API client's history and sends nothing. Secret variable values and other credentials never appear: they show as {{name}} or (redacted).";

    internal const string CollectionText = "The collection's id or name.";
    internal const string DescriptionText = "The OpenAPI description: a .json, .yaml or .yml file under the folder of the open solution, as a full path or relative to it, or the address or path the collection was imported from. Omit for the one it was imported from.";
    internal const string ModeText = "history reads the latest response of each request from the API client's history and sends nothing; send sends each request now, with the environment.";
    internal const string EnvironmentText = "The environment to resolve {{variables}} with, by name. Omit for the API client's active one; 'none' for no environment.";
    internal const string UnsafeText = "With mode send, also send POST, PUT, PATCH, DELETE and other requests that can change data. Needs the Start programs level.";
    internal const string ProblemsText = "List only the requests that failed, have warnings or were not checked; the totals still count them all.";
    internal const string RequestsText = "At most this many requests in the list, 1 to 500.";
    internal const string FindingsText = "At most this many findings for each request, 1 to 50.";
    internal const int DefaultRequests = 100;
    internal const int DefaultFindings = 10;
    private const int MostRequests = 500;
    private const int MostFindings = 50;
    private const int MostNotCalled = 200;
    private const int MostProblems = 20;
    private const int MostText = 300;

    public async Task<ApiContractToolReport> CheckAsync(string collection, string? description, ApiContractToolMode mode, string? environment, bool includeUnsafe, bool problemsOnly,
        int maxRequests, int maxFindingsPerRequest, IProgress<ProgressNotificationValue>? progress, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(mode)) throw new McpException("mode is history or send.");
        var send = mode == ApiContractToolMode.Send;
        if (send && !options.Allows(McpAccess.Control))
            throw new McpException("Mode send sends requests, which needs the user to let agents control WpfStudio under Settings > Agents. Mode history reads the API client's history and sends nothing.");
        if (includeUnsafe && !send) throw new McpException("includeUnsafe applies to mode send only: mode history sends nothing.");
        if (includeUnsafe && !options.Allows(McpAccess.Launch))
            throw new McpException("includeUnsafe sends requests that can change data on their server, so it needs the user to turn on Start programs under Settings > Agents, as api_send does for such a request. Without it, mode send sends only GET, HEAD and OPTIONS requests.");
        maxRequests = Math.Clamp(maxRequests, 1, MostRequests);
        maxFindingsPerRequest = Math.Clamp(maxFindingsPerRequest, 1, MostFindings);

        var target = await CollectionAsync(collection, cancellationToken).ConfigureAwait(false);
        var path = await DescriptionPathAsync(description, target, cancellationToken).ConfigureAwait(false);
        string? named = string.IsNullOrWhiteSpace(environment) ? null : environment.Trim().Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : environment.Trim();
        ApiContractToolRun run;
        try
        {
            run = await ToolInput.WithProgressAsync(narration => host.CheckAsync(new(target.Id, path, send, includeUnsafe, named), narration, cancellationToken), progress, "API contract check", cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception)
        {
            throw new McpException(exception.Message);
        }

        var listed = run.Requests.Where(request => !problemsOnly || request.Outcome != ApiContractToolOutcome.Passed).ToList();
        var rows = listed.Take(maxRequests).Select(request => Row(request, maxFindingsPerRequest)).ToList();
        var notes = new List<string>();
        if (listed.Count > rows.Count) notes.Add($"The list shows {rows.Count} of {listed.Count} requests; the totals count them all. Raise maxRequests (at most {MostRequests}) or set problemsOnly to see others.");
        if (run.NotCalled.Count > MostNotCalled) notes.Add($"notCalled shows {MostNotCalled} of {run.NotCalled.Count} operations.");
        if (run.Requests.Count == 0) notes.Add("The collection has no saved requests.");
        if (run.Cancelled) notes.Add("The check was cancelled before every request was looked at.");
        var totals = new ApiContractToolTotals(run.Requests.Count, Count(ApiContractToolOutcome.Passed), Count(ApiContractToolOutcome.Warning), Count(ApiContractToolOutcome.Failed),
            Count(ApiContractToolOutcome.NotChecked), run.Operations, run.NotCalled.Count);
        return new(Clip(run.Collection), Clip(run.Description), run.DescriptionVersion, mode, totals, rows,
            [.. run.NotCalled.Take(MostNotCalled).Select(operation => new ApiContractToolOperationRow(operation.Method, Clip(operation.Path),
                ToolInput.Clip(operation.OperationId, MostText), ToolInput.Clip(operation.Summary, MostText), operation.Deprecated ? true : null))],
            run.Environment.Length == 0 ? null : run.Environment, run.Cancelled ? true : null,
            run.Problems.Count == 0 ? null : [.. run.Problems.Take(MostProblems).Select(Clip)],
            notes.Count == 0 ? null : string.Join(" ", notes));

        int Count(ApiContractToolOutcome outcome) => run.Requests.Count(request => request.Outcome == outcome);
    }

    private static ApiContractToolRequestRow Row(ApiContractToolRequest request, int maxFindings)
    {
        var findings = request.Findings.Take(maxFindings).Select(finding => new ApiContractToolFindingRow(Clip(finding.Path), finding.Rule, Clip(finding.Expected), Clip(finding.Actual), finding.Severity)).ToList();
        var notListed = request.Findings.Count - findings.Count + request.FindingsOmitted;
        return new(request.Id, Clip(request.Name), request.Method, ToolInput.Clip(request.Url, 1000) ?? "", request.Outcome, request.Folder.Length == 0 ? null : Clip(request.Folder),
            request.Operation, request.Status, findings.Count == 0 ? null : findings, notListed == 0 ? null : notListed, request.NotChecked);
    }

    private async Task<ApiContractToolCollection> CollectionAsync(string collection, CancellationToken cancellationToken)
    {
        var wanted = (collection ?? "").Trim();
        if (wanted.Length == 0) throw new McpException("Give the collection's id or name.");
        var all = await host.GetCollectionsAsync(cancellationToken).ConfigureAwait(false);
        if (all.FirstOrDefault(candidate => candidate.Id == wanted) is { } byId) return byId;
        var named = all.Where(candidate => candidate.Name.Trim().Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (named.Count == 1) return named[0];
        if (named.Count > 1) throw new McpException($"{named.Count} collections are named '{wanted}'; give one's id: {string.Join(", ", named.Take(20).Select(candidate => candidate.Id))}.");
        throw new McpException(all.Count == 0
            ? "The API client has no collections. The user makes or imports them in View > API client."
            : $"No collection has the id or name '{Clip(wanted)}'. The collections are: {string.Join(", ", all.Take(30).Select(candidate => $"'{candidate.Name}' ({candidate.Id})"))}{(all.Count > 30 ? $" and {all.Count - 30} more" : "")}.");
    }

    /// <summary>
    /// The description to read: null for the one the collection was imported from, or a file under the solution's folder. An address
    /// an agent names is never fetched, and a file anywhere else is never read.
    /// </summary>
    private async Task<string?> DescriptionPathAsync(string? description, ApiContractToolCollection collection, CancellationToken cancellationToken)
    {
        var given = (description ?? "").Trim();
        var source = collection.ImportSource?.Trim();
        if (given.Length == 0)
            return string.IsNullOrEmpty(source)
                ? throw new McpException($"The collection '{collection.Name}' was not imported from an OpenAPI description. Give description: the path of one under the folder of the open solution.")
                : null;
        if (!string.IsNullOrEmpty(source) && string.Equals(given, source, StringComparison.OrdinalIgnoreCase)) return null;
        if (given.Contains("://", StringComparison.Ordinal) || given.StartsWith("//", StringComparison.Ordinal) || given.StartsWith(@"\\", StringComparison.Ordinal))
            throw new McpException("The check does not fetch an address or read a network share. Give a description file under the folder of the open solution, or omit description for the one the collection was imported from.");
        var full = await ToolInput.FilePathAsync(studio, given, cancellationToken).ConfigureAwait(false);
        if (Path.GetExtension(full).ToLowerInvariant() is not (".json" or ".yaml" or ".yml"))
            throw new McpException($"{full} is not a .json, .yaml or .yml file. An OpenAPI description is one of those.");
        if (!File.Exists(full)) throw new McpException($"{full} does not exist.");
        return full;
    }

    private static string Clip(string text) => ToolInput.Clip(text, MostText) ?? "";
}
