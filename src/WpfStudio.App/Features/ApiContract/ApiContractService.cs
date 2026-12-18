using System.IO;
using WpfStudio.Api.Contract;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;

namespace WpfStudio.App.Features.ApiContract;

/// <summary>Where a description comes from: a file, or the copy the API client kept when the collection was imported.</summary>
public enum ApiContractDescriptionKind { File, ImportedCopy }

/// <summary>A description the form offers in its dropdown.</summary>
/// <param name="Path">The file; null for the imported copy, which is read by the collection's id.</param>
public sealed record ApiContractDescriptionChoice(string Text, ApiContractDescriptionKind Kind, string? Path)
{
    public override string ToString() => Text;
}

/// <summary>
/// The check as the form and the agents' tool both run it, over the API client's own collections, environments, history and
/// sender. Members are called on the UI thread: they read the API client's state there and do the work on the thread pool.
/// </summary>
internal sealed class ApiContractService(ApiClientViewModel client, Func<string, CancellationToken, Task<string?>> loadImportedCopy)
{
    public ApiClientViewModel Client => client;

    /// <summary>
    /// The description a collection was imported from, when it was an OpenAPI 3 one: its file while that is still there, otherwise
    /// the copy kept with the collection. Never the address it was fetched from: the check reads nothing from the network.
    /// </summary>
    public static ApiContractDescriptionChoice? Imported(ApiCollection collection)
    {
        if (collection.Source is not { } source || !source.Format.StartsWith("OpenAPI", StringComparison.OrdinalIgnoreCase)) return null;
        var location = source.Location.Trim();
        if (IsLocalFile(location) && File.Exists(location)) return new("Imported from " + Path.GetFileName(location), ApiContractDescriptionKind.File, location);
        return collection.HasSpecification ? new("Imported copy of " + Shorten(location), ApiContractDescriptionKind.ImportedCopy, null) : null;
    }

    private static bool IsLocalFile(string location) =>
        location.Length > 0 && !location.Contains("://", StringComparison.Ordinal) && Path.IsPathFullyQualified(location);

    // Without a query or fragment, which can carry a key, and short enough for a dropdown.
    private static string Shorten(string location)
    {
        var end = location.IndexOfAny(['?', '#']);
        var shown = end >= 0 ? location[..end] : location;
        return shown.Length == 0 ? "the description" : shown.Length > 60 ? "…" + shown[^59..] : shown;
    }

    /// <summary>The OpenAPI descriptions under the solution's folder, found by a bounded search on the thread pool.</summary>
    public static Task<IReadOnlyList<string>> FindDescriptionsAsync(string? folder, CancellationToken cancellationToken) =>
        folder is null ? Task.FromResult<IReadOnlyList<string>>([]) : Task.Run(() => ApiContractDiscovery.Find(folder, cancellationToken), cancellationToken);

    /// <summary>Reads a description. Throws <see cref="InvalidOperationException"/> with a sentence when it cannot be read.</summary>
    public async Task<ApiContractDocument> LoadAsync(ApiCollection collection, ApiContractDescriptionChoice choice, CancellationToken cancellationToken)
    {
        try
        {
            if (choice.Kind == ApiContractDescriptionKind.File) return await ApiContractDocument.LoadAsync(choice.Path!, cancellationToken);
            var text = await loadImportedCopy(collection.Id, cancellationToken)
                ?? throw new InvalidOperationException($"The copy of the description kept with {collection.Name} is gone. Import the description again, or choose its file.");
            var name = Imported(collection)?.Text ?? "Imported copy";
            return await Task.Run(() => ApiContractDocument.Parse(text, name), cancellationToken);
        }
        catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The description could not be read: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Checks every request of the collection. Only the run's copies change while it goes; afterwards a token the sign-in renewed is
    /// kept, as it is after a collection run, because with rotating refresh tokens the old one is spent.
    /// </summary>
    public async Task<ApiContractReport> CheckAsync(ApiContractDocument document, ApiCollection collection, ApiEnvironment? environment, bool send, bool includeUnsafe,
        IProgress<ApiContractProgress>? progress, CancellationToken cancellationToken)
    {
        var copy = ApiJson.Clone(collection);
        var environmentCopy = environment is null ? null : ApiJson.Clone(environment);
        var runner = send ? new ApiContractRunner(client.Sender, null) : new ApiContractRunner(null, ApiContractRunner.FromHistory(client.ResponseHistory));
        var options = new ApiContractRunOptions { Mode = send ? ApiContractSourceMode.Send : ApiContractSourceMode.History, IncludeUnsafe = send && includeUnsafe };
        var report = await Task.Run(() => runner.CheckAsync(document, copy, environmentCopy, options, progress, cancellationToken), CancellationToken.None);
        await KeepTokensAsync(collection, report);
        return report;
    }

    private async Task KeepTokensAsync(ApiCollection collection, ApiContractReport report)
    {
        if (report.CollectionToken is null && report.RequestTokens.Count == 0) return;
        bool Apply(ApiCollection target)
        {
            var changed = report.CollectionToken is { } token && StoreMerge.SetCollectionToken(target, token);
            foreach (var (id, renewed) in report.RequestTokens) changed |= StoreMerge.SetRequestToken(target, id, renewed);
            return changed;
        }
        if (Apply(collection)) await client.UpdateCollectionAsync(collection, Apply);
        foreach (var (id, renewed) in report.RequestTokens)
            foreach (var tab in client.Tabs.Where(tab => tab.CollectionId == collection.Id && tab.SavedRequestId == id)) tab.Auth.TokenRenewed(ApiJson.Clone(renewed));
    }
}
