using System.IO;
using WpfStudio.Core.Packages;

namespace WpfStudio.App.Features.Packages;

/// <summary>Solution-wide package lists and the single restore after a reviewed edit. Every command runs in the target's folder, so its global.json picks the SDK.</summary>
public sealed partial class NuGetPackageService
{
    /// <summary>Lists that ask the package sources (newer, vulnerable or deprecated versions) can take a while on a slow feed.</summary>
    private static readonly TimeSpan SourceListTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan LocalListTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RestoreTimeout = TimeSpan.FromMinutes(10);
    private readonly PackageSettingsStore? _settings;

    public async Task<PackageListReport> ListAsync(PackageListRequest request, CancellationToken cancellationToken)
    {
        var target = Path.GetFullPath(request.TargetPath);
        var directory = Directory.Exists(target) ? target : Path.GetDirectoryName(target)!;
        var timeout = request.Kind == PackageListKind.Installed ? LocalListTimeout : SourceListTimeout;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            var sdk = await _process.RunAsync(directory, ["--version"], null, limit.Token).ConfigureAwait(false);
            var sdkVersion = sdk.ExitCode == 0 ? sdk.Output.Trim() : null;
            if (sdkVersion is not null && PackageVersions.IsExact(sdkVersion) && !PackageVersions.IsAtLeast(sdkVersion, PackageListReader.MinimumJsonSdk))
                throw new PackageListException(PackageListReader.OldSdkMessage(sdkVersion));
            var result = await _process.RunAsync(directory, CreateListArguments(target, request, sdkVersion), null, limit.Token).ConfigureAwait(false);
            return PackageListReader.Read(result.ExitCode, result.Output, result.Error, sdkVersion);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PackageListException($"dotnet list package did not finish within {timeout.TotalMinutes:0} minutes. Check the connection to the package sources, then try again.");
        }
    }

    /// <summary>The <c>dotnet list package</c> command line; never a shell, and nothing from the user but the target path.</summary>
    public static IReadOnlyList<string> CreateListArguments(string targetPath, PackageListRequest request, string? sdkVersion)
    {
        var args = new List<string> { "list", Path.GetFullPath(targetPath), "package" };
        switch (request.Kind)
        {
            case PackageListKind.Outdated:
                args.Add("--outdated");
                if (request.IncludePrerelease) args.Add("--include-prerelease");
                if (request.Range == PackageUpdateRange.Minor) args.Add("--highest-minor");
                else if (request.Range == PackageUpdateRange.Patch) args.Add("--highest-patch");
                break;
            case PackageListKind.Vulnerable: args.Add("--vulnerable"); break;
            case PackageListKind.Deprecated: args.Add("--deprecated"); break;
        }
        if (request.IncludeTransitive) args.Add("--include-transitive");
        args.AddRange(["--format", "json", "--output-version", "1"]);
        // SDK 10 restores before listing unless told not to; reading packages must not change obj folders behind the user's back.
        if (sdkVersion is not null && int.TryParse(sdkVersion.Split('.')[0], out var major) && major >= 10) args.Add("--no-restore");
        return args;
    }

    public async Task<IReadOnlyList<PackageSource>> ReadSourcesAsync(string directory, CancellationToken cancellationToken) =>
        (await EvaluateSourcesAsync(directory, cancellationToken).ConfigureAwait(false)).Sources;

    /// <summary>The enabled feeds that apply in a folder, or none with what went wrong.</summary>
    private async Task<(IReadOnlyList<PackageSource> Sources, string? Problem)> EvaluateSourcesAsync(string directory, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(LocalListTimeout);
        try
        {
            var result = await _process.RunAsync(directory, PackageFeedCommand.List(), null, limit.Token).ConfigureAwait(false);
            return result.ExitCode == 0 ? (ParseSources(result.Output), null) : ([], "Could not evaluate NuGet sources: " + ShortError(result.Display));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ([], $"dotnet nuget list source did not finish within {LocalListTimeout.TotalMinutes:0} minutes.");
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return ([], ex.Message);
        }
    }

    public async Task<PackageProcessResult> RestoreAsync(string targetPath, IProgress<string>? output, CancellationToken cancellationToken)
    {
        var target = Path.GetFullPath(targetPath);
        if (!await _mutation.WaitAsync(0, cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("Another package change is already running.");
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(RestoreTimeout);
            string[] args = ["restore", target, "--verbosity", "minimal"];
            output?.Report("dotnet " + string.Join(" ", args.Select(x => x.Contains(' ', StringComparison.Ordinal) ? '"' + x + '"' : x)));
            try { return await _process.RunAsync(Path.GetDirectoryName(target)!, args, output, limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new(-1, "", $"Restore did not finish within {RestoreTimeout.TotalMinutes:0} minutes and was stopped.");
            }
        }
        finally { _mutation.Release(); }
    }

    public Task<PackageSettings> LoadSettingsAsync() => _settings?.LoadAsync() ?? Task.FromResult(new PackageSettings());
    public Task SaveSettingsAsync(PackageSettings settings) => _settings?.SaveAsync(settings) ?? Task.CompletedTask;
}
