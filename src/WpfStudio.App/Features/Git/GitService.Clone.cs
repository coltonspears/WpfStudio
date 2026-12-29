using System.IO;
using System.Text;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>What to clone and where to.</summary>
/// <param name="Target">The folder of the new repository. It may exist only if it is empty.</param>
/// <param name="Branch">The branch to check out; null for the repository's own choice.</param>
/// <param name="LatestOnly">Without history, which is much smaller for a large repository.</param>
public sealed record GitCloneRequest(string Address, string Target, string? Branch, bool LatestOnly, bool Submodules);

public sealed partial class GitService
{
    /// <summary>Clones a repository. When that fails or is cancelled, what it made is removed again.</summary>
    /// <param name="line">Receives each line of progress, on any thread.</param>
    public async Task CloneAsync(GitCloneRequest request, Action<string> line, CancellationToken cancellationToken = default)
    {
        if (GitCloneAddress.Problem(request.Address) is { } problem) throw new ArgumentException(problem, nameof(request));
        var target = Path.GetFullPath(request.Target);
        var existed = Directory.Exists(target);
        if (File.Exists(target) || existed && Directory.EnumerateFileSystemEntries(target).Any()) throw new IOException($"{target} already exists and is not empty.");
        var parent = Path.GetDirectoryName(target) ?? throw new IOException("Choose a folder that is not the root of a drive.");
        Directory.CreateDirectory(parent);
        List<string> arguments = ["clone", "--progress"];
        if (request.Branch is { Length: > 0 } branch) arguments.Add("--branch=" + branch);
        if (request.LatestOnly) arguments.Add("--depth=1");
        if (request.Submodules) arguments.Add("--recurse-submodules");
        if (request is { LatestOnly: true, Submodules: true }) arguments.Add("--shallow-submodules");
        arguments.AddRange(["--", GitCloneAddress.Normalize(request.Address), target]);
        try
        {
            await RunAsync(parent, arguments, cancellationToken, signIn: true, errorLine: line);
        }
        catch
        {
            // Git tidies up after itself, but not when it is stopped.
            await Task.Run(() => RemoveClone(target, keepFolder: existed), CancellationToken.None);
            throw;
        }
    }

    /// <summary>Makes the folder a repository, with a .gitignore for .NET when it has none.</summary>
    public async Task InitializeAsync(string directory, CancellationToken cancellationToken = default)
    {
        await RunAsync(directory, ["init"], cancellationToken);
        var ignore = Path.Combine(directory, ".gitignore");
        if (!File.Exists(ignore)) await File.WriteAllTextAsync(ignore, NewIgnoreFile, cancellationToken);
    }

    internal const string NewIgnoreFile = """
        # Build output
        [Bb]in/
        [Oo]bj/
        artifacts/
        TestResults/

        # Settings of one user or tool
        .vs/
        .idea/
        *.user
        *.suo

        # Packages and publishing
        *.nupkg
        *.snupkg
        *.pubxml.user

        # Secrets
        *.pfx
        .env

        """;

    /// <summary>Git marks its objects read-only, which Windows does not delete.</summary>
    /// <param name="keepFolder">True for a folder that was there before, and empty.</param>
    internal static void RemoveClone(string target, bool keepFolder)
    {
        try
        {
            if (!Directory.Exists(target)) return;
            var everything = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.EnumerateFiles(target, "*", everything)) File.SetAttributes(file, FileAttributes.Normal);
            if (!keepFolder)
            {
                Directory.Delete(target, recursive: true);
                return;
            }
            foreach (var file in Directory.EnumerateFiles(target)) File.Delete(file);
            foreach (var folder in Directory.EnumerateDirectories(target)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What is left is in the way of a second try, which says so.
        }
    }

    /// <summary>Reads what a command writes as it comes. A line of progress ends in a carriage return, to be written over by the next.</summary>
    private static async Task<(string Text, bool Truncated)> ReadLinesAsync(StreamReader reader, Action<string> line)
    {
        var kept = new StringBuilder();
        var current = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer)) > 0)
        {
            foreach (var letter in buffer.AsMemory(0, count).ToArray())
            {
                if (letter is not ('\r' or '\n'))
                {
                    current.Append(letter);
                    continue;
                }
                if (current.Length == 0) continue;
                var text = current.ToString();
                current.Clear();
                // Progress is only for the reader; what is left explains a failure.
                if (GitCloneProgress.Parse(text) is null && kept.Length < OutputLimit) kept.AppendLine(text);
                line(text);
            }
        }
        if (current.Length > 0) kept.Append(current);
        return (kept.ToString(), false);
    }
}
