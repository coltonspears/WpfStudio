using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WpfStudio.Core.Packages;

namespace WpfStudio.App.Features.Packages;

/// <summary>
/// Searching any source, and managing the sources. A source NuGet's V3 search answers over plain HTTP is searched that way, as before;
/// every other one (a folder, a V2 feed, a feed that wants credentials) through <c>dotnet package search</c> in the project's folder,
/// so its nuget.config chain, stored credentials and credential providers apply. The IDE never reads or stores a credential itself.
/// </summary>
public sealed partial class NuGetPackageService
{
    private static readonly TimeSpan SdkSearchTimeout = TimeSpan.FromMinutes(2);
    /// <summary>What reading each source's service index showed, by address. Only answers that will not change by signing in are kept.</summary>
    private readonly ConcurrentDictionary<string, PackageFeedProbe> _probes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The SDK version of each folder (global.json can differ), asked once.</summary>
    private readonly ConcurrentDictionary<string, Task<string?>> _sdkVersions = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Set once a search showed the SDK has no <c>dotnet package search</c>; later searches say so without running it.</summary>
    private volatile bool _sdkSearchMissing;

    public async Task<PackageFeedAnswer> SearchFeedAsync(PackageSource source, string directory, string query, bool prerelease, CancellationToken cancellationToken)
    {
        var probe = await ProbeAsync(source, cancellationToken).ConfigureAwait(false);
        if (PackageFeedSearch.Choose(source.Address, probe) == PackageFeedRoute.Direct)
        {
            try
            {
                return new(await SearchAsync(source, query, prerelease, cancellationToken).ConfigureAwait(false), null);
            }
            catch (Exception ex) when (IsSourceFailure(ex, cancellationToken))
            {
                _probes.TryRemove(source.Address, out _);
            }
        }
        var (output, problem) = await RunSdkSearchAsync(source, directory, PackageFeedSearch.Arguments(SdkSourceKey(source), query, prerelease), cancellationToken).ConfigureAwait(false);
        if (output is null) return new([], problem);
        var items = output.Packages.Select(hit => new PackageSearchItem(hit.Id, hit.Version, hit.Description, hit.Authors, hit.Downloads, hit.ProjectUrl, [hit.Version])).ToArray();
        return new(items, output.AllProblems.FirstOrDefault() is { } text ? PackageFeedSearch.Describe(text, probe == PackageFeedProbe.NeedsSignIn) : null);
    }

    public async Task<IReadOnlyList<string>> GetFeedVersionsAsync(PackageSource source, string directory, string packageId, bool prerelease, CancellationToken cancellationToken)
    {
        ValidatePackageId(packageId);
        var probe = await ProbeAsync(source, cancellationToken).ConfigureAwait(false);
        // Versions come from the package base address, which a V3 feed without a search service can still have.
        if (PackageFeedSearch.Choose(source.Address, probe) == PackageFeedRoute.Direct || PackageFeedSearch.IsHttp(source.Address) && probe == PackageFeedProbe.NoSearchService)
        {
            try
            {
                return await GetVersionsAsync(source, packageId, prerelease, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsSourceFailure(ex, cancellationToken)) { }
        }
        var (output, problem) = await RunSdkSearchAsync(source, directory, PackageFeedSearch.VersionArguments(SdkSourceKey(source), packageId.Trim(), prerelease), cancellationToken).ConfigureAwait(false);
        if (output is null) throw new InvalidOperationException(problem!.Sentence);
        var versions = PackageFeedSearch.Versions(output, packageId, prerelease);
        if (versions.Count == 0 && output.AllProblems.FirstOrDefault() is { } text) throw new InvalidOperationException(PackageFeedSearch.Describe(text, probe == PackageFeedProbe.NeedsSignIn).Sentence);
        return versions;
    }

    /// <summary>
    /// The name of a source as nuget.config knows it, which is how its stored credentials are found; the address when the name was made
    /// up from it (the short list has no names) or would read as an option.
    /// </summary>
    private static string SdkSourceKey(PackageSource source) =>
        source.Name.Length == 0 || source.Name.StartsWith('-') || source.Name.Equals(source.Address, StringComparison.OrdinalIgnoreCase) ? source.Address : source.Name;

    /// <summary>Runs one search command; returns its JSON, or null and the problem when there is none to read.</summary>
    private async Task<(PackageFeedSearchOutput? Output, PackageFeedProblem? Problem)> RunSdkSearchAsync(PackageSource source, string directory, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (_sdkSearchMissing) return (null, new(PackageFeedProblemKind.OldSdk, PackageFeedSearch.OldSdkSentence));
        if (!Directory.Exists(directory)) return (null, new(PackageFeedProblemKind.Other, "The project's folder no longer exists. Refresh the pane."));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(SdkSearchTimeout);
        try
        {
            if (!PackageFeedSearch.SupportsSdkSearch(await SdkVersionAsync(directory, limit.Token).ConfigureAwait(false)))
                return (null, new(PackageFeedProblemKind.OldSdk, PackageFeedSearch.OldSdkSentence));
            var result = await _process.RunAsync(directory, args, null, limit.Token).ConfigureAwait(false);
            if (PackageFeedSearch.Parse(result.Output) is { } output) return (output, null);
            if (PackageFeedSearch.IsMissingCommand(result.Display))
            {
                _sdkSearchMissing = true;
                return (null, new(PackageFeedProblemKind.OldSdk, PackageFeedSearch.OldSdkSentence));
            }
            return (null, PackageFeedSearch.Describe(ShortError(result.Display) is { Length: > 0 } error ? error : $"dotnet package search exited with code {result.ExitCode}."));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, new(PackageFeedProblemKind.Unreachable, $"{source.Name} did not answer within {SdkSearchTimeout.TotalMinutes:0} minutes. Try again later, or search another source."));
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return (null, new(PackageFeedProblemKind.Other, "dotnet could not be started: " + ex.Message));
        }
    }

    private async Task<string?> SdkVersionAsync(string directory, CancellationToken cancellationToken)
    {
        var task = _sdkVersions.GetOrAdd(directory, ReadSdkVersionAsync);
        var version = await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        // A failed read is asked again next time rather than remembered.
        if (version is null) _sdkVersions.TryRemove(new(directory, task));
        return version;
    }

    private async Task<string?> ReadSdkVersionAsync(string directory)
    {
        try
        {
            using var limit = new CancellationTokenSource(LocalListTimeout);
            var result = await _process.RunAsync(directory, ["--version"], null, limit.Token).ConfigureAwait(false);
            return result.ExitCode == 0 ? result.Output.Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug(ex, "Failed to read SDK version");
            return null;
        }
    }

    /// <summary>Reads the service index of an HTTP source once (a folder is never probed). 401 and 403 mean sign-in; anything but V3 JSON means the SDK.</summary>
    private async Task<PackageFeedProbe> ProbeAsync(PackageSource source, CancellationToken cancellationToken)
    {
        if (!PackageFeedSearch.IsHttp(source.Address)) return PackageFeedProbe.NotProbed;
        if (_probes.TryGetValue(source.Address, out var known)) return known;
        PackageFeedProbe probe;
        try
        {
            using var response = await _http.GetAsync(source.Address, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            // Neither is remembered: signing in, or the feed coming back, changes the answer.
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return PackageFeedProbe.NeedsSignIn;
            if (!response.IsSuccessStatusCode) return PackageFeedProbe.Failed;
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var limited = await ReadBoundedAsync(input, 1024 * 1024, "The service index is too large.", cancellationToken).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(limited, cancellationToken: cancellationToken).ConfigureAwait(false);
            probe = json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("resources", out var resources) || resources.ValueKind != JsonValueKind.Array
                ? PackageFeedProbe.NotV3
                : resources.EnumerateArray().Any(resource => Text(resource, "@type").StartsWith("SearchQueryService", StringComparison.Ordinal)) ? PackageFeedProbe.Searchable : PackageFeedProbe.NoSearchService;
        }
        // A V2 feed answers with XML, and a web page with HTML.
        catch (Exception ex) when (ex is JsonException or InvalidDataException && !cancellationToken.IsCancellationRequested)
        {
            probe = PackageFeedProbe.NotV3;
        }
        catch (Exception ex) when (IsSourceFailure(ex, cancellationToken))
        {
            return PackageFeedProbe.Failed;
        }
        _probes[source.Address] = probe;
        return probe;
    }

    /// <summary>A failure of the source (not of the IDE, and not a cancellation the caller asked for).</summary>
    private static bool IsSourceFailure(Exception ex, CancellationToken cancellationToken) => !cancellationToken.IsCancellationRequested
        && ex is HttpRequestException or InvalidOperationException or InvalidDataException or JsonException or TaskCanceledException or IOException;

    // ------------------------------------------------------------------ the sources

    public async Task<PackageFeedSourceList> ListFeedSourcesAsync(string directory, string? solutionDirectory, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(LocalListTimeout);
        var user = PackageFeedConfig.UserConfigPath();
        var config = await ReadFeedConfigAsync(directory, cancellationToken).ConfigureAwait(false);
        var targets = await Task.Run(() => Targets(solutionDirectory ?? directory, user), cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await _process.RunAsync(directory, PackageFeedCommand.List(), null, limit.Token).ConfigureAwait(false);
            if (result.ExitCode != 0) return new([], config, targets, "The sources could not be listed: " + ShortError(result.Display));
            var unreadable = config.Unreadable.Count == 0 ? null : "This nuget.config is not valid XML, so NuGet cannot read it: " + string.Join(", ", config.Unreadable);
            return new(PackageFeedList.WithFiles(PackageFeedList.Parse(result.Output), config), config, targets, unreadable);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new([], config, targets, "dotnet nuget list source did not finish within a minute.");
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug(ex, "Failed to start dotnet nuget list source");
            return new([], config, targets, "dotnet could not be started: " + ex.Message);
        }
    }

    public Task<PackageFeedConfigChain> ReadFeedConfigAsync(string directory, CancellationToken cancellationToken) =>
        Task.Run(() => PackageFeedConfig.Load(directory, PackageFeedConfig.UserConfigPath()), cancellationToken);

    /// <summary>Where a new source can go: the nuget.config nearest the solution (or a new one beside it), and the user's own config.</summary>
    private static IReadOnlyList<PackageFeedTarget> Targets(string solutionDirectory, string userConfig)
    {
        var targets = new List<PackageFeedTarget>();
        if (PackageFeedConfig.Nearest(solutionDirectory, userConfig) is { } nearest) targets.Add(new($"The solution's nuget.config ({nearest})", nearest, true));
        else targets.Add(new($"A new nuget.config beside the solution ({Path.Combine(solutionDirectory, "nuget.config")})", Path.Combine(solutionDirectory, "nuget.config"), false));
        targets.Add(new($"Your user nuget.config ({userConfig})", userConfig, File.Exists(userConfig)));
        return targets;
    }

    public async Task<PackageProcessResult> ChangeFeedSourceAsync(string directory, PackageFeedChange change, string? password, IProgress<string>? output, CancellationToken cancellationToken)
    {
        var args = change.Arguments(password);
        if (!await _mutation.WaitAsync(0, cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("Another package change is already running.");
        try
        {
            // The SDK refuses to add to a file that does not exist; the new file holds nothing but an empty source list.
            if (change.Kind == PackageFeedChangeKind.Add && change.ConfigFile is { } file && !File.Exists(file))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllTextAsync(file, PackageFeedConfig.NewFileText, cancellationToken).ConfigureAwait(false);
                output?.Report("Created " + file);
            }
            output?.Report(PackageFeedCommand.Display(args));
            var scrubbed = output is null ? null : new ScrubbedProgress(output, password);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(LocalListTimeout);
            var result = await _process.RunAsync(directory, args, scrubbed, limit.Token).ConfigureAwait(false);
            return new(result.ExitCode, PackageFeedCommand.Scrub(result.Output, password), PackageFeedCommand.Scrub(result.Error, password));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(-1, "", "dotnet nuget did not finish within a minute and was stopped.");
        }
        finally
        {
            _mutation.Release();
            // A changed source may answer differently now.
            _probes.Clear();
        }
    }

    /// <summary>Passes each line on at once, in order, with the secret taken out.</summary>
    private sealed class ScrubbedProgress(IProgress<string> inner, string? secret) : IProgress<string>
    {
        public void Report(string value) => inner.Report(PackageFeedCommand.Scrub(value, secret));
    }
}
