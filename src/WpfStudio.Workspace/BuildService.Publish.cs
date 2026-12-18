using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class BuildService
{
    /// <summary>
    /// Runs <c>dotnet</c> with <paramref name="arguments"/> (a <c>publish</c> command the Publish dialog made) the way a build
    /// runs: the same process handling, output lines and diagnostics for the Problems list, and Cancel ends the process.
    /// </summary>
    public async Task<BuildResult> PublishAsync(string projectPath, IReadOnlyList<string> arguments, IProgress<BuildOutputEvent>? progress = null, CancellationToken cancellationToken = default)
    {
        var path = Path.GetFullPath(projectPath);
        if (!File.Exists(path)) throw new FileNotFoundException("The project to publish does not exist.", path);
        if (arguments is not ["publish", ..]) throw new ArgumentException("Only a dotnet publish command is run here.", nameof(arguments));
        var directory = Path.GetDirectoryName(path)!;
        var output = new BuildOutput(progress, directory);
        return await RunProcessAsync(ProcessRunner.DotNet(directory, [.. arguments]), output, cancellationToken).ConfigureAwait(false);
    }
}
