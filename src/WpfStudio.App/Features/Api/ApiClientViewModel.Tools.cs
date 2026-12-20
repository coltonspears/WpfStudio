using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Export;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;
using WpfStudio.Api.Testing;
using WpfStudio.Core.IO;

namespace WpfStudio.App.Features.Api;

/// <summary>Copy as, curl import, .http and Postman export, OAuth sign-in, and the collection runner.</summary>
public sealed partial class ApiClientViewModel
{
    // ------------------------------------------------------------------ copying

    /// <summary>
    /// Copies the request as a curl, PowerShell, C#, JavaScript, or Python snippet with variables filled in. Credentials and
    /// secret variables are left as placeholders unless <paramref name="includeCredentials"/> is chosen.
    /// </summary>
    internal void CopyAs(ApiRequestTabViewModel tab, SnippetTarget target, bool includeCredentials)
    {
        try
        {
            var snippet = RequestSnippets.Generate(target, tab.ToModel(), FindCollection(tab.CollectionId), CurrentEnvironment, includeCredentials);
            var what = RequestSnippets.Label(target);
            CopyText(
                snippet,
                includeCredentials
                    ? $"Copied as {what}, with credentials. Paste it only where it is safe to."
                    : $"Copied as {what}. Credentials and secret variables were left as placeholders.");
        }
        catch (ApiRequestException exception)
        {
            Status = exception.Message;
        }
    }

    internal void CopyText(string text, string done)
    {
        Status = _clipboard.TrySetText(text) ? done : "Another application is using the clipboard. Try again.";
    }

    internal Task<string?> PromptAsync(string title, string message, string defaultValue) =>
        _dialogs.PromptAsync(title, message, defaultValue);

    // ------------------------------------------------------------------ curl

    /// <summary>
    /// Opens a curl command as a new request: the one on the clipboard, or one pasted into a prompt. It is only read,
    /// never run.
    /// </summary>
    [RelayCommand]
    private async Task ImportCurlAsync()
    {
        var text = _clipboard.TryGetText();
        if (text is null || !CurlImporter.LooksLikeCurl(text))
        {
            text = await _dialogs.PromptAsync(
                "Import a curl command",
                "Paste a curl command, as copied from a browser's developer tools or API documentation. It is read, not run.",
                "curl ");
        }

        if (string.IsNullOrWhiteSpace(text) || text.Trim() == "curl")
        {
            return;
        }

        CurlImport import;
        try
        {
            import = CurlImporter.Parse(text);
        }
        catch (FormatException exception)
        {
            await _dialogs.ShowErrorAsync("Import a curl command", exception.Message);
            return;
        }

        var collection = SelectedNode?.Collection;
        Open(new ApiRequestTabViewModel(this, import.Request, collection?.Id, null, isDirty: true));
        Status = "Opened the curl command as a new request."
            + (import.Warnings.Count > 0 ? " " + string.Join(" ", import.Warnings) : " Save it to keep it.");
    }

    // ------------------------------------------------------------------ export

    [RelayCommand]
    private Task ExportHttpFileAsync(ApiTreeNode? node) =>
        ExportAsAsync(node, "an .http file", "HTTP request file (*.http)|*.http", ".http", HttpFile.Export, ExportNotes.Http);

    [RelayCommand]
    private Task ExportPostmanAsync(ApiTreeNode? node) =>
        ExportAsAsync(node, "a Postman collection", "Postman collection v2.1 (*.json)|*.json", ".postman_collection.json", PostmanExporter.Export, ExportNotes.Postman);

    private async Task ExportAsAsync(
        ApiTreeNode? node,
        string what,
        string filter,
        string extension,
        Func<ApiCollection, ApiFolder?, string> export,
        Func<ApiCollection, ApiFolder?, IReadOnlyList<string>> leftOut)
    {
        node ??= SelectedNode;
        if (node is null)
        {
            return;
        }

        var folder = node.IsRequest ? node.Parent?.Folder : node.Folder;
        var name = folder?.Name ?? node.Collection.Name;
        var path = await _files.SaveFileAsync($"Export {name} as {what}", filter, SafeFileName(name) + extension);
        if (path is null)
        {
            return;
        }

        try
        {
            await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(export(node.Collection, folder)), _lifetime.Token);
            Status = ExportNotes.Status(name, what, leftOut(node.Collection, folder));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = "The export could not be written: " + exception.Message;
        }
        catch (OperationCanceledException)
        {
        }
    }

    // ------------------------------------------------------------------ OAuth 2.0

    /// <summary>"Get new token" in a request's Auth section: the request's variables and collection fill in the settings.</summary>
    internal Task<OAuthToken?> RequestTokenAsync(ApiRequestTabViewModel tab, OAuthSettings settings, CancellationToken cancellationToken) =>
        RequestTokenAsync(settings, tab.ToModel(), FindCollection(tab.CollectionId), cancellationToken);

    private async Task<OAuthToken?> RequestTokenAsync(
        OAuthSettings settings,
        ApiRequest? request,
        ApiCollection? collection,
        CancellationToken cancellationToken)
    {
        var context = new OAuthContext(
            settings,
            request,
            collection is null ? null : ApiJson.Clone(collection),
            CurrentEnvironment is { } environment ? ApiJson.Clone(environment) : null);
        Action<Uri>? openBrowser = _desktop is null ? null : address => _desktop.OpenUrl(address.AbsoluteUri);
        Status = settings.Grant == OAuthGrant.AuthorizationCode
            ? "Sign in in the browser window that opened. WpfStudio waits up to five minutes."
            : "Asking the authorization server for a token…";
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try
        {
            var token = await OAuthClient.RequestTokenAsync(Sender, context, openBrowser, null, linked.Token);
            Status = "Got a new token. " + OAuthClient.DescribeExpiry(token, _time.GetLocalNow());
            return token;
        }
        catch (ApiRequestException exception)
        {
            Status = "No token: " + exception.Message;
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            Status = "Sign-in cancelled";
        }

        return null;
    }

    // ------------------------------------------------------------------ the collection runner

    /// <summary>Opens the runner for a collection or folder; a request runs its folder.</summary>
    [RelayCommand]
    private void RunCollection(ApiTreeNode? node)
    {
        node ??= SelectedNode ?? (SelectedTab is { } tab && FindCollection(tab.CollectionId) is { } collection
            ? Tree.FirstOrDefault(item => item.Collection == collection)
            : null);
        if (node is null)
        {
            Status = "Choose a collection or folder in the sidebar to run.";
            return;
        }

        if (Runner?.RunCommand.IsRunning == true)
        {
            Status = "A run is in progress. Stop it or wait for it to finish first.";
            return;
        }

        var folder = node.IsRequest ? node.Parent?.Folder : node.Folder;
        var previous = Runner;
        Runner = new ApiRunnerViewModel(this, node.Collection, folder, CurrentEnvironment?.Name ?? "");
        previous?.Dispose();
    }

    internal void CloseRunner(ApiRunnerViewModel runner)
    {
        runner.RunCancelCommand.Execute(null);
        if (ReferenceEquals(Runner, runner))
        {
            Runner = null;
        }

        runner.Dispose();
    }

    internal async Task<RunReport?> RunAsync(
        ApiRunnerViewModel runner,
        RunOptions options,
        IProgress<RunProgress> progress,
        CancellationToken cancellationToken)
    {
        var collection = runner.Collection;
        var environment = CurrentEnvironment;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        RunReport report;
        try
        {
            report = await new CollectionRunner(Sender).RunAsync(collection, runner.Folder, environment, options, progress, linked.Token);
        }
        catch (ArgumentException exception)
        {
            Status = "The run could not start: " + exception.Message;
            return null;
        }

        if (_lifetime.IsCancellationRequested)
        {
            return report;
        }

        var captured = report.CapturedVariables;
        if (captured.Count > 0 && environment is not null)
        {
            StoreMerge.SetVariables(environment.Variables, captured);
            await UpdateEnvironmentAsync(environment, variables => StoreMerge.SetVariables(variables, captured));
        }

        bool Apply(ApiCollection target)
        {
            var changed = environment is null && StoreMerge.SetVariables(target.Variables, captured);
            if (report.CollectionToken is { } token)
            {
                changed |= StoreMerge.SetCollectionToken(target, token);
            }

            foreach (var (id, renewed) in report.RequestTokens)
            {
                changed |= StoreMerge.SetRequestToken(target, id, renewed);
            }

            return changed;
        }

        if (Apply(collection))
        {
            await UpdateCollectionAsync(collection, Apply);
        }

        foreach (var (id, renewed) in report.RequestTokens)
        {
            foreach (var tab in Tabs.Where(tab => tab.CollectionId == collection.Id && tab.SavedRequestId == id))
            {
                tab.Auth.TokenRenewed(ApiJson.Clone(renewed));
            }
        }

        if (report.RequestTokens.Count > 0)
        {
            ScheduleSessionSave();
        }

        _messenger.Send(new ApiEnvironmentChangedMessage());
        Status = report.Summary;
        return report;
    }

    /// <summary>Asks for the CSV or JSON file whose rows a run takes, starting in the given folder or the solution's.</summary>
    internal Task<string?> PickDataFileAsync(string? folder) => _files.OpenFileAsync(
        "Choose a data file: each row is one pass of the run",
        "Data files (*.csv;*.json)|*.csv;*.json;*.tsv;*.txt|All files (*.*)|*.*",
        folder ?? WorkspaceDirectory);

    /// <summary>The runner's memory of data files for the open solution, kept in the API client's own folder.</summary>
    internal ApiDataRunSettings DataRunSettings => new(ApiDataRunSettings.PathFor(_store.Directory, WorkspaceDirectory));

    /// <summary>The results as CSV, one line per request with a data run's row values, for a spreadsheet.</summary>
    internal async Task ExportRunCsvAsync(RunReport report)
    {
        var name = SafeFileName(report.Folder.Length > 0 ? report.Folder : report.Collection) + ".run.csv";
        var path = await _files.SaveFileAsync("Save the results as CSV", "CSV (*.csv)|*.csv", name);
        if (path is null)
        {
            return;
        }

        try
        {
            // With a byte order mark, so a spreadsheet reads the file as UTF-8.
            await AtomicFile.WriteAsync(
                path,
                [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(RunReportExporter.ToCsv(report))],
                _lifetime.Token);
            Status = "Saved the results to " + path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = "The results could not be saved: " + exception.Message;
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal async Task ExportRunAsync(RunReport report, bool junit)
    {
        var name = SafeFileName(report.Folder.Length > 0 ? report.Folder : report.Collection) + (junit ? ".junit.xml" : ".run.json");
        var path = await _files.SaveFileAsync(
            junit ? "Save the results as JUnit XML" : "Save the results as JSON",
            junit ? "JUnit XML (*.xml)|*.xml" : "JSON (*.json)|*.json",
            name);
        if (path is null)
        {
            return;
        }

        try
        {
            await AtomicFile.WriteAsync(
                path,
                Encoding.UTF8.GetBytes(junit ? RunReportExporter.ToJUnitXml(report) : RunReportExporter.ToJson(report)),
                _lifetime.Token);
            Status = "Saved the results to " + path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = "The results could not be saved: " + exception.Message;
        }
        catch (OperationCanceledException)
        {
        }
    }
}
