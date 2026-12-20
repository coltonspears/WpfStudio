using WpfStudio.Contracts;
using WpfStudio.Core.Run;

namespace WpfStudio.Workspace;

/// <summary>Run with Hot Reload: <c>dotnet watch</c> builds and starts the project, then applies each saved C# change to the running program.</summary>
public sealed partial class BuildService
{
    /// <summary>
    /// Runs <c>dotnet watch run</c> for <paramref name="request"/>'s project until it ends or <paramref name="cancellationToken"/> is
    /// cancelled, which ends the watcher, <c>dotnet run</c> and the program together. Without a console to ask, dotnet watch
    /// restarts the program itself when a change cannot be applied in place.
    /// </summary>
    public async Task<BuildResult> WatchAsync(BuildRequest request, IProgress<BuildOutputEvent>? progress = null, CancellationToken cancellationToken = default)
    {
        var path = Path.GetFullPath(request.Path);
        if (!path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Choose a C# startup project to run with Hot Reload.", nameof(request));
        if (!File.Exists(path)) throw new FileNotFoundException("The startup project does not exist.", path);
        if (await Task.Run(() => ProjectDiscovery.RequiresFrameworkMSBuild(path), cancellationToken).ConfigureAwait(false))
            throw new NotSupportedException("Hot Reload needs an SDK-style project. This project file needs Visual Studio's MSBuild, which dotnet watch cannot use: use Run without debugging (Ctrl+F5).");
        // Like Run, from the project's folder, so that its global.json chooses the SDK.
        var directory = Path.GetDirectoryName(path)!;
        var start = ProcessRunner.DotNet(directory, CreateWatchArguments(request with { Path = path }).ToArray());
        foreach (var variable in DotnetWatchOutput.Environment) start.Environment[variable.Key] = variable.Value;
        return await RunProcessAsync(start, new BuildOutput(progress, directory, watch: true), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>dotnet watch run --non-interactive</c> with the configuration, framework and launch profile of <paramref name="request"/>;
    /// dotnet watch passes them on to <c>dotnet run</c>. Non-interactive, because nobody can answer its console prompts here.
    /// </summary>
    public static IReadOnlyList<string> CreateWatchArguments(BuildRequest request)
    {
        var args = new List<string> { "watch", "run", "--non-interactive", "--project", request.Path, "--configuration", request.Configuration };
        if (!string.IsNullOrWhiteSpace(request.TargetFramework)) args.AddRange(["--framework", request.TargetFramework]);
        if (!string.IsNullOrWhiteSpace(request.LaunchProfile)) args.AddRange(["--launch-profile", request.LaunchProfile]);
        if (!string.IsNullOrWhiteSpace(request.Arguments))
        {
            args.Add("--");
            args.AddRange(SplitArguments(request.Arguments));
        }
        return args;
    }
}
