using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.History;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>Response history, event streams and WebSockets, and requests found in the solution's code.</summary>
public sealed partial class ApiClientViewModel
{
    private Action<string, int, int>? _openAt;

    /// <summary>Find in solution, in the sidebar.</summary>
    public ApiCodeRequestsViewModel CodeSearch { get; }

    /// <summary>Where saved requests keep their responses: a folder per solution, so it changes with the solution.</summary>
    internal ResponseHistoryStore ResponseHistory { get; private set; }

    internal CancellationToken Lifetime => _lifetime.Token;

    private void WorkspaceChangedForStreams(WorkspaceSnapshot? workspace)
    {
        var store = new ResponseHistoryStore(Path.Combine(_store.Directory, "responses"), workspace?.Path);
        if (store.Directory != ResponseHistory.Directory)
        {
            ResponseHistory = store;
            foreach (var tab in Tabs)
            {
                tab.History.Reset();
            }
        }

        CodeSearch.WorkspaceChanged(workspace);
    }

    /// <summary>Opens a file of the solution at a line, or just the file when the shell cannot go to a line.</summary>
    internal void OpenCode(string path, int line, int column)
    {
        if (_openAt is not null)
        {
            _openAt(path, line, column);
        }
        else
        {
            _openFile?.Invoke(path);
        }
    }

    internal string ResolveVariables(ApiRequestTabViewModel tab, string text) =>
        new VariableResolver(FindCollection(tab.CollectionId)?.Variables, CurrentEnvironment?.Variables).Resolve(text);

    // ------------------------------------------------------------------ response history

    // Secret variables, including a token a capture just stored, are put back as {{name}} wherever their values appear.
    private async Task RecordResponseAsync(
        ApiRequestTabViewModel tab,
        ApiRequest request,
        ApiResponse response,
        ApiCollection? sent,
        ApiEnvironment? environment)
    {
        var redact = new VariableResolver(
            FindCollection(tab.CollectionId)?.Variables ?? sent?.Variables,
            CurrentEnvironment?.Variables ?? environment?.Variables).Redact;
        try
        {
            await tab.History.RecordAsync(response, request, sent, environment, redact);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = "The response could not be kept in its history: " + exception.Message;
        }
    }

    /// <summary>"Clear response history" in a request's menu: forgets what it received, examples included.</summary>
    [RelayCommand]
    private async Task ClearResponseHistoryAsync(ApiTreeNode? node)
    {
        node ??= SelectedNode;
        if (node?.Request is not { } request)
        {
            return;
        }

        if (!await _dialogs.ConfirmAsync("Clear response history", $"Forget every response kept for '{node.Name}', examples included?"))
        {
            return;
        }

        var open = Tabs
            .Where(tab => tab.SavedRequestId == request.Id && tab.CollectionId == node.Collection.Id)
            .ToList();
        foreach (var tab in open)
        {
            await tab.History.ForgetAsync();
        }

        if (open.Count == 0)
        {
            ForgetResponses([request.Id]);
        }

        Status = $"Cleared the response history of {node.Name}";
    }

    /// <summary>Deleted requests take their responses with them.</summary>
    private void ForgetResponses(IEnumerable<string> requestIds)
    {
        var store = ResponseHistory;
        foreach (var id in requestIds)
        {
            store.DeleteAsync(id, _lifetime.Token)
                .Forget(fault => Report("A response history could not be removed: " + fault.Message));
        }
    }

    // ------------------------------------------------------------------ streams

    private void EventStreamStarted(ApiRequestTabViewModel tab, ApiResponse head)
    {
        if (!tab.Stream.EventsStarted())
        {
            return;
        }

        tab.Response = ApiResponseViewModel.From(head);
        tab.ResponseSection = ApiRequestTabViewModel.StreamSection;
        Status = "Receiving events. Stop ends the stream.";
    }

    private void EventStreamEnded(ApiRequestTabViewModel tab, ApiResponse head)
    {
        EventStreamStarted(tab, head);
        if (tab.Stream.EventsEnded())
        {
            Status = StreamStatus(tab);
        }
    }

    /// <summary>The send failed: true when that ended the tab's live event stream, which keeps its events in view.</summary>
    private bool EventStreamBroke(ApiRequestTabViewModel tab, string ending)
    {
        if (!tab.Stream.EventsFailed(ending))
        {
            return false;
        }

        Status = StreamStatus(tab);
        return true;
    }

    /// <summary>
    /// Sends the request, showing an event stream as it arrives. A failure after an event stream's headers ends the stream and leaves
    /// its events in view, instead of a failed response: null then, with nothing more to show.
    /// </summary>
    private async Task<ApiResponse?> SendShowingEventsAsync(
        ApiRequestTabViewModel tab,
        ApiRequest request,
        ApiCollection? sent,
        ApiEnvironment? environment,
        CancellationToken cancellationToken)
    {
        // Made here, on the UI thread, so the stream's start is reported there.
        var started = new Progress<ApiResponse>(head => EventStreamStarted(tab, head));
        try
        {
            return await Sender.SendAsync(
                request,
                sent,
                environment,
                (head, stream, token) => tab.Stream.ReadEventsAsync(started, head, stream, token),
                cancellationToken);
        }
        catch (ApiRequestException exception)
        {
            if (!EventStreamBroke(tab, "The connection was lost: " + exception.Message))
            {
                throw;
            }
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            if (!EventStreamBroke(tab, "Stopped."))
            {
                throw;
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (!EventStreamBroke(tab, "The connection was lost: " + exception.Message))
            {
                throw;
            }
        }

        return null;
    }

    private static string StreamStatus(ApiRequestTabViewModel tab) =>
        tab.Stream.StateText + (tab.Stream.CountText.Length > 0 ? " " + tab.Stream.CountText + "." : "");

    private async Task ConnectWebSocketAsync(
        ApiRequestTabViewModel tab,
        ApiRequest request,
        ApiCollection? collection,
        ApiCollection? sent,
        ApiEnvironment? environment,
        OAuthToken? requestToken,
        OAuthToken? collectionToken,
        CancellationToken cancellationToken)
    {
        Status = $"Connecting to {request.Url}…";
        tab.ResponseSection = ApiRequestTabViewModel.StreamSection;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try
        {
            if (tab.Stream.IsHub)
            {
                await tab.Stream.ConnectHubAsync(request, sent, environment, linked.Token);
            }
            else
            {
                await tab.Stream.ConnectAsync(request, sent, environment, linked.Token);
            }

            Status = tab.Stream.StateText;
        }
        catch (ApiRequestException exception)
        {
            tab.Stream.StateText = "Not connected: " + exception.Message;
            Status = "Could not connect: " + exception.Message;
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            tab.Stream.StateText = "Not connected";
            Status = "Connection cancelled";
        }

        if (_lifetime.IsCancellationRequested)
        {
            return;
        }

        await KeepRenewedTokensAsync(tab, request, requestToken, collection, sent, collectionToken);
    }

    // ------------------------------------------------------------------ requests from code

    /// <summary>Opens a request found in code as a new tab, not saved yet.</summary>
    internal void OpenFromCode(ApiRequest request)
    {
        Open(new ApiRequestTabViewModel(this, request, null, null, isDirty: true));
        Status = "Opened the request found in code. Set {{baseUrl}} in an environment, or save it to a collection, to send it.";
    }

    /// <summary>
    /// Adds requests to the collection named after their project, creating it when there is none, and skipping those it
    /// already has by method and address. The number added, or -1 when the collection could not be saved.
    /// </summary>
    internal async Task<int> AddCodeRequestsAsync(string projectName, List<ApiRequest> requests)
    {
        var name = projectName.Trim().Length > 0 ? projectName.Trim() : "Requests from code";
        var collection = _collections.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        var created = collection is null;
        collection ??= new ApiCollection { Name = name };
        var added = CodeRequests.AddMissing(collection, requests);
        if (added == 0)
        {
            return 0;
        }

        if (created)
        {
            _collections.Add(collection);
        }

        if (!await SaveCollectionAsync(collection))
        {
            return -1;
        }

        RebuildTree();
        if (Tree.FirstOrDefault(item => item.Collection == collection) is { } node)
        {
            node.IsExpanded = true;
        }

        SidebarView = "Collections";
        return added;
    }
}
