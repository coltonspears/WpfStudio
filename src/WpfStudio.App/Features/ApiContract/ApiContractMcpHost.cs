using WpfStudio.Api.Contract;
using WpfStudio.App.Features.Api;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.ApiContract;

/// <summary>
/// api_contract_check's calls, carried to the API client on the UI thread. The tool has already checked the access level and the
/// description's path; this reads the collection and environment as the API client holds them and runs the check the form runs.
/// </summary>
internal sealed class ApiContractMcpHost(IUiDispatcher dispatcher, ApiClientViewModel client, Func<string, CancellationToken, Task<string?>> loadImportedCopy) : IApiContractToolHost
{
    private readonly ApiContractService _service = new(client, loadImportedCopy);

    public Task<IReadOnlyList<ApiContractToolCollection>> GetCollectionsAsync(CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await client.InitializeAsync();
        return (IReadOnlyList<ApiContractToolCollection>)[.. client.Collections.Select(collection =>
            new ApiContractToolCollection(collection.Id, collection.Name, ApiContractService.Imported(collection) is null ? null : collection.Source!.Location))];
    }, cancellationToken);

    public Task<ApiContractToolRun> CheckAsync(ApiContractToolQuery query, IProgress<StudioProgress> progress, CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await client.InitializeAsync();
        var collection = client.Collections.FirstOrDefault(candidate => candidate.Id == query.CollectionId)
            ?? throw new InvalidOperationException("The collection is no longer in the API client.");
        var environment = query.Environment is null ? client.CurrentEnvironment
            : query.Environment.Length == 0 ? null
            : client.Environments.FirstOrDefault(candidate => candidate.Id.Length > 0 && candidate.Name.Equals(query.Environment, StringComparison.OrdinalIgnoreCase))
              ?? throw new InvalidOperationException($"The API client has no environment named '{query.Environment}'. Its environments are: {string.Join(", ", client.Environments.Where(candidate => candidate.Id.Length > 0).Select(candidate => candidate.Name))}.");
        var choice = query.DescriptionPath is { } path
            ? new ApiContractDescriptionChoice(System.IO.Path.GetFileName(path), ApiContractDescriptionKind.File, path)
            : ApiContractService.Imported(collection) ?? throw new InvalidOperationException($"{collection.Name} was not imported from an OpenAPI 3 description that is still at hand. Give the path of one under the folder of the open solution.");
        var document = await _service.LoadAsync(collection, choice, cancellationToken);
        var report = await _service.CheckAsync(document, collection, environment, query.Send, query.IncludeUnsafe, new ApiContractProgressRelay(progress), cancellationToken);
        return Run(report);
    }, cancellationToken);

    private static ApiContractToolRun Run(ApiContractReport report) => new(report.Collection, report.Description, report.DescriptionVersion, report.Environment, report.Cancelled,
        [.. report.Results.Select(result => new ApiContractToolRequest(result.RequestId, result.Name, result.Folder, result.Method, result.Url, Outcome(result.Outcome), result.Operation?.Label, result.StatusCode,
            [.. result.Findings.Select(finding => new ApiContractToolFinding(finding.Path, finding.Rule, finding.Expected, finding.Actual,
                finding.Severity == ApiContractSeverity.Error ? ApiContractToolSeverity.Error : ApiContractToolSeverity.Warning))],
            result.FindingsOmitted, result.NotChecked))],
        [.. report.NotCalled.Select(operation => new ApiContractToolOperation(operation.Method, operation.Path, operation.OperationId, operation.Summary, operation.Deprecated))],
        report.Operations, report.Problems);

    private static ApiContractToolOutcome Outcome(ApiContractOutcome outcome) => outcome switch
    {
        ApiContractOutcome.Passed => ApiContractToolOutcome.Passed,
        ApiContractOutcome.Warning => ApiContractToolOutcome.Warning,
        ApiContractOutcome.Failed => ApiContractToolOutcome.Failed,
        _ => ApiContractToolOutcome.NotChecked,
    };

    /// <summary>Starts the call on the UI thread and waits for it there; a failure the check did not put into words still reaches the agent as one.</summary>
    private async Task<T> OnUiAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        Task<T>? started = null;
        await dispatcher.InvokeAsync(() =>
        {
            try
            {
                started = action();
            }
            catch (Exception exception)
            {
                started = Task.FromException<T>(exception);
            }
        }, cancellationToken).ConfigureAwait(false);
        try
        {
            return await started!.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or InvalidOperationException))
        {
            throw new InvalidOperationException(exception.Message, exception);
        }
    }

    /// <summary>The check's progress, told to the agent as the IDE's other long tools tell theirs.</summary>
    private sealed class ApiContractProgressRelay(IProgress<StudioProgress> progress) : IProgress<ApiContractProgress>
    {
        public void Report(ApiContractProgress value) =>
            progress.Report(new StudioProgress(value.Current is null ? "Checked the responses" : "Checking " + value.Current, value.Done, value.Total));
    }
}
