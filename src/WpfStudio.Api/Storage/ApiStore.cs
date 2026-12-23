using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Core.IO;

namespace WpfStudio.Api.Storage;

/// <summary>Keeps secrets unreadable on disk. The application protects them for the Windows user; tests keep them as they are.</summary>
public interface ISecretProtector
{
    string Protect(string value);
    /// <summary>Throws when the value was protected for another user or machine.</summary>
    string Unprotect(string value);
}

/// <summary>Stores secrets as they are. For tests, and for platforms without a user-bound protection.</summary>
public sealed class PlainSecretProtector : ISecretProtector
{
    public static PlainSecretProtector Instance { get; } = new();
    public string Protect(string value) => value;
    public string Unprotect(string value) => value;
}

/// <summary>The environments, and which one requests use.</summary>
public sealed class EnvironmentFile
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
    public List<ApiEnvironment> Environments { get; set; } = [];
    public string? ActiveEnvironmentId { get; set; }
}

/// <summary>The request tabs that were open, so they come back with unsaved edits intact.</summary>
public sealed class SessionFile
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
    public List<SessionTab> Tabs { get; set; } = [];
    public int SelectedIndex { get; set; }
}

public sealed class SessionTab
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
    public ApiRequest Request { get; set; } = new();
    public string? CollectionId { get; set; }
    /// <summary>The saved request this tab edits, or null for a request not saved to a collection yet.</summary>
    public string? SavedRequestId { get; set; }
    public bool IsDirty { get; set; }
}

/// <summary>
/// Where the API client keeps its work: one file per collection, with the OpenAPI document it came from beside it, the
/// environments, the history of sent requests and the open tabs. Secret variables and credentials typed into requests
/// are protected before they reach disk.
/// </summary>
public sealed class ApiStore(string directory, ISecretProtector protector)
{
    public const int HistoryLimit = 100;
    private const string ProtectedPrefix = "protected:";
    private readonly string _collections = Path.Combine(directory, "collections");

    public string Directory { get; } = directory;

    /// <summary>Messages about files that could not be read, collected while loading so the workbench can show them.</summary>
    public List<string> Problems { get; } = [];

    // Files that could not be read and could not be set aside either: saving would replace them, so they are not saved in this run.
    private readonly HashSet<string> _keepUnsaved = new(StringComparer.OrdinalIgnoreCase);

    public async Task<List<ApiCollection>> LoadCollectionsAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<ApiCollection>();
        if (!System.IO.Directory.Exists(_collections)) return result;
        foreach (var path in System.IO.Directory.EnumerateFiles(_collections, "*.json").Where(path => !path.EndsWith(".openapi.json", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                await using var stream = SharedFile.OpenRead(path);
                if (await JsonSerializer.DeserializeAsync<ApiCollection>(stream, ApiJson.Options, cancellationToken).ConfigureAwait(false) is { } collection)
                {
                    collection.Id = Path.GetFileNameWithoutExtension(path);
                    collection.HasSpecification = File.Exists(SpecificationPath(collection.Id));
                    result.Add(Reveal(collection));
                }
            }
            // The file is left where it is: only collections that were read are ever saved, so it is never replaced.
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
            { Problems.Add($"{Path.GetFileName(path)} could not be read and is left as it is: {exception.Message}"); }
        }
        return result.OrderBy(collection => collection.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // Saves and updates of collections and environments take turns, so an update never reads a file a save is replacing.
    private readonly SemaphoreSlim _writes = new(1, 1);

    public async Task SaveCollectionAsync(ApiCollection collection, CancellationToken cancellationToken = default)
    {
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await WriteCollectionAsync(collection, cancellationToken).ConfigureAwait(false); }
        finally { _writes.Release(); }
    }

    private Task WriteCollectionAsync(ApiCollection collection, CancellationToken cancellationToken) =>
        AtomicFile.WriteAsync(CollectionPath(collection.Id), JsonSerializer.SerializeToUtf8Bytes(Conceal(collection), ApiJson.Options), cancellationToken);

    /// <summary>
    /// Applies one change, such as a captured value or a renewed token, to the collection as it is on disk now, and saves
    /// it when <paramref name="change"/> says it changed something. Another WpfStudio window may have saved the
    /// collection since it was loaded here; writing a whole copy from memory would undo that. False, with nothing
    /// written, when the collection is no longer on disk or cannot be read.
    /// </summary>
    public async Task<bool> UpdateCollectionAsync(string id, Func<ApiCollection, bool> change, CancellationToken cancellationToken = default)
    {
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = CollectionPath(id);
            if (!File.Exists(path)) return false;
            ApiCollection? current;
            try
            {
                await using var stream = SharedFile.OpenRead(path);
                current = await JsonSerializer.DeserializeAsync<ApiCollection>(stream, ApiJson.Options, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException) { return false; }
            if (current is null) return false;
            current.Id = id;
            current.HasSpecification = File.Exists(SpecificationPath(id));
            if (change(Reveal(current))) await WriteCollectionAsync(current, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally { _writes.Release(); }
    }

    /// <summary>
    /// Applies one change to the environments as they are on disk now, as <see cref="UpdateCollectionAsync"/> does for a
    /// collection. False, with nothing written, when the file cannot be read.
    /// </summary>
    public async Task<bool> UpdateEnvironmentsAsync(Func<EnvironmentFile, bool> change, CancellationToken cancellationToken = default)
    {
        const string name = "environments.json";
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = Path.Combine(Directory, name);
            if (_keepUnsaved.Contains(name)) return false;
            EnvironmentFile? file = new();
            if (File.Exists(path))
            {
                try
                {
                    await using var stream = SharedFile.OpenRead(path);
                    file = await JsonSerializer.DeserializeAsync<EnvironmentFile>(stream, ApiJson.Options, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException) { return false; }
                if (file is null) return false;
            }
            foreach (var environment in file.Environments) RevealVariables(environment.Variables);
            if (change(file)) await WriteEnvironmentsAsync(file, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally { _writes.Release(); }
    }

    public Task DeleteCollectionAsync(string id) => Task.Run(() =>
    {
        foreach (var path in new[] { CollectionPath(id), SpecificationPath(id) }) if (File.Exists(path)) File.Delete(path);
    });

    public Task SaveSpecificationAsync(string collectionId, string specification, CancellationToken cancellationToken = default) =>
        AtomicFile.WriteAsync(SpecificationPath(collectionId), System.Text.Encoding.UTF8.GetBytes(specification), cancellationToken);

    public async Task<string?> LoadSpecificationAsync(string collectionId, CancellationToken cancellationToken = default)
    {
        var path = SpecificationPath(collectionId);
        return File.Exists(path) ? await SharedFile.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false) : null;
    }

    public async Task<EnvironmentFile> LoadEnvironmentsAsync(CancellationToken cancellationToken = default)
    {
        var file = await ReadAsync<EnvironmentFile>("environments.json", cancellationToken).ConfigureAwait(false) ?? new EnvironmentFile();
        foreach (var environment in file.Environments) RevealVariables(environment.Variables);
        return file;
    }

    public async Task SaveEnvironmentsAsync(EnvironmentFile file, CancellationToken cancellationToken = default)
    {
        await _writes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await WriteEnvironmentsAsync(file, cancellationToken).ConfigureAwait(false); }
        finally { _writes.Release(); }
    }

    private Task WriteEnvironmentsAsync(EnvironmentFile file, CancellationToken cancellationToken)
    {
        var copy = ApiJson.Clone(file);
        foreach (var environment in copy.Environments) ConcealVariables(environment.Variables);
        return WriteAsync("environments.json", copy, cancellationToken);
    }

    public async Task<List<HistoryEntry>> LoadHistoryAsync(CancellationToken cancellationToken = default)
    {
        var history = await ReadAsync<List<HistoryEntry>>("history.json", cancellationToken).ConfigureAwait(false) ?? [];
        foreach (var entry in history) RevealRequest(entry.Request);
        return history;
    }

    public Task SaveHistoryAsync(IEnumerable<HistoryEntry> history, CancellationToken cancellationToken = default)
    {
        var copy = ApiJson.Clone(history.Take(HistoryLimit).ToList());
        foreach (var entry in copy) ConcealRequest(entry.Request);
        return WriteAsync("history.json", copy, cancellationToken);
    }

    public async Task<SessionFile> LoadSessionAsync(CancellationToken cancellationToken = default)
    {
        var session = await ReadAsync<SessionFile>("session.json", cancellationToken).ConfigureAwait(false) ?? new SessionFile();
        foreach (var tab in session.Tabs) RevealRequest(tab.Request);
        return session;
    }

    public Task SaveSessionAsync(SessionFile session, CancellationToken cancellationToken = default)
    {
        var copy = ApiJson.Clone(session);
        foreach (var tab in copy.Tabs) ConcealRequest(tab.Request);
        return WriteAsync("session.json", copy, cancellationToken);
    }

    public Task<T?> ReadSettingsAsync<T>(string name, CancellationToken cancellationToken = default) where T : class => ReadAsync<T>(name, cancellationToken);
    public Task WriteSettingsAsync<T>(string name, T value, CancellationToken cancellationToken = default) => WriteAsync(name, value, cancellationToken);

    private string CollectionPath(string id) => Path.Combine(_collections, SafeId(id) + ".json");
    private string SpecificationPath(string id) => Path.Combine(_collections, SafeId(id) + ".openapi.json");

    // Ids are generated, but a collection file copied in by hand must not be able to name a path outside the folder.
    private static string SafeId(string id)
    {
        var safe = new string(id.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return safe.Length == 0 ? throw new ArgumentException("A collection id must contain letters or digits.", nameof(id)) : safe;
    }

    private async Task<T?> ReadAsync<T>(string name, CancellationToken cancellationToken) where T : class
    {
        var path = Path.Combine(Directory, name);
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = SharedFile.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<T>(stream, ApiJson.Options, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            SetAside(path, name, exception.Message);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _keepUnsaved.Add(name);
            Problems.Add($"{name} could not be read, so it will not be saved over until WpfStudio is started again: {exception.Message}");
            return null;
        }
    }

    /// <summary>
    /// Moves a file that could not be read, perhaps one written by a newer WpfStudio, out of the way under another name, so
    /// the empty one that replaces it does not destroy it. When it cannot be moved, it is not saved over in this run.
    /// </summary>
    private void SetAside(string path, string name, string reason)
    {
        var aside = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
        try
        {
            File.Move(path, aside);
            Problems.Add($"{name} could not be read ({reason}). It was kept as {Path.GetFileName(aside)} in {Directory}, and a new {name} was started.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _keepUnsaved.Add(name);
            Problems.Add($"{name} could not be read ({reason}) and could not be set aside ({exception.Message}), so it will not be saved over until WpfStudio is started again.");
        }
    }

    private Task WriteAsync<T>(string name, T value, CancellationToken cancellationToken) =>
        _keepUnsaved.Contains(name)
            ? Task.FromException(new IOException($"{name} could not be read when WpfStudio started, and saving it now would replace it."))
            : AtomicFile.WriteAsync(Path.Combine(Directory, name), JsonSerializer.SerializeToUtf8Bytes(value, ApiJson.Options), cancellationToken);

    // ------------------------------------------------------------------ secrets

    private ApiCollection Conceal(ApiCollection collection)
    {
        var copy = ApiJson.Clone(collection);
        ConcealVariables(copy.Variables);
        ConcealAuth(copy.Auth); copy.Proxy.Password = Protect(copy.Proxy.Password);
        foreach (var (request, _) in copy.AllRequests()) ConcealRequest(request);
        foreach (var (request, _) in copy.AllRequests()) Grpc.GrpcProtoPaths.Store(request.Grpc, _collections);
        return copy;
    }

    private ApiCollection Reveal(ApiCollection collection)
    {
        RevealVariables(collection.Variables);
        RevealAuth(collection.Auth); collection.Proxy.Password = Unprotect(collection.Proxy.Password);
        foreach (var (request, _) in collection.AllRequests()) RevealRequest(request);
        foreach (var (request, _) in collection.AllRequests()) Grpc.GrpcProtoPaths.Load(request.Grpc, _collections);
        return collection;
    }

    private void ConcealRequest(ApiRequest request) { ConcealAuth(request.Auth); request.Proxy.Password = Protect(request.Proxy.Password); }
    private void RevealRequest(ApiRequest request) { RevealAuth(request.Auth); request.Proxy.Password = Unprotect(request.Proxy.Password); }

    private void ConcealAuth(ApiAuth auth)
    {
        auth.Token = Protect(auth.Token); auth.Password = Protect(auth.Password); auth.KeyValue = Protect(auth.KeyValue);
        if (auth.OAuth is not { } oauth) return;
        oauth.ClientSecret = Protect(oauth.ClientSecret); oauth.Password = Protect(oauth.Password);
        if (oauth.Token is { } token) { token.AccessToken = Protect(token.AccessToken); token.RefreshToken = Protect(token.RefreshToken); }
    }

    private void RevealAuth(ApiAuth auth)
    {
        auth.Token = Unprotect(auth.Token); auth.Password = Unprotect(auth.Password); auth.KeyValue = Unprotect(auth.KeyValue);
        if (auth.OAuth is not { } oauth) return;
        oauth.ClientSecret = Unprotect(oauth.ClientSecret); oauth.Password = Unprotect(oauth.Password);
        if (oauth.Token is not { } token) return;
        token.AccessToken = Unprotect(token.AccessToken); token.RefreshToken = Unprotect(token.RefreshToken);
        // A token that could not be read back is no token: the next send asks for a new one.
        if (token.AccessToken.Length == 0) oauth.Token = null;
    }

    private void ConcealVariables(List<KeyValue> variables) { foreach (var variable in variables.Where(variable => variable.Secret)) variable.Value = Protect(variable.Value); }
    private void RevealVariables(List<KeyValue> variables) { foreach (var variable in variables.Where(variable => variable.Secret)) variable.Value = Unprotect(variable.Value); }

    // Empty values and references to variables ({{token}}) are not secrets, and stay readable in the file.
    private string Protect(string value) => value.Length == 0 || IsReference(value) ? value : ProtectedPrefix + protector.Protect(value);

    private string Unprotect(string value)
    {
        if (!value.StartsWith(ProtectedPrefix, StringComparison.Ordinal)) return value;
        try { return protector.Unprotect(value[ProtectedPrefix.Length..]); }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            const string problem = "Some saved secrets were protected by another Windows user or computer and were cleared. Enter them again.";
            if (!Problems.Contains(problem)) Problems.Add(problem);
            return "";
        }
    }

    private static bool IsReference(string value)
    {
        var trimmed = value.Trim();
        return trimmed.StartsWith("{{", StringComparison.Ordinal) && trimmed.EndsWith("}}", StringComparison.Ordinal) && trimmed.IndexOf("}}", StringComparison.Ordinal) == trimmed.Length - 2;
    }
}
