using WpfStudio.Core.Tasks;

namespace WpfStudio.Core.Projects;

/// <summary>The publish options the properties page offers. Empty strings mean the project's own setting applies.</summary>
public sealed record PublishOptions(string Configuration, string RuntimeIdentifier, bool SelfContained, bool SingleFile, bool ReadyToRun);

/// <summary>The <c>dotnet publish</c> command for a project and the options chosen on the Publish page.</summary>
public static class PublishCommand
{
    public static IReadOnlyList<string> Arguments(string projectPath, PublishOptions options)
    {
        var arguments = new List<string> { "publish", projectPath, "-c", string.IsNullOrWhiteSpace(options.Configuration) ? "Release" : options.Configuration };
        if (!string.IsNullOrWhiteSpace(options.RuntimeIdentifier)) arguments.AddRange(["-r", options.RuntimeIdentifier]);
        // Self-contained, single-file and ReadyToRun output is for one runtime; without one the SDK refuses them, so they are only passed with one.
        if (!string.IsNullOrWhiteSpace(options.RuntimeIdentifier))
        {
            arguments.Add(options.SelfContained ? "--self-contained" : "--no-self-contained");
            if (options.SingleFile) arguments.Add("-p:PublishSingleFile=true");
            if (options.ReadyToRun) arguments.Add("-p:PublishReadyToRun=true");
        }
        return arguments;
    }

    /// <summary>The command as it would be typed in a Windows terminal.</summary>
    public static string CommandLine(string projectPath, PublishOptions options) =>
        "dotnet " + string.Join(" ", Arguments(projectPath, options).Select(TaskCommandLine.QuoteForWindows));

    /// <summary>Null when the options can be published, otherwise why not.</summary>
    public static string? Problem(PublishOptions options) =>
        string.IsNullOrWhiteSpace(options.RuntimeIdentifier) && (options.SelfContained || options.SingleFile || options.ReadyToRun)
            ? "Choose a target runtime: self-contained, single-file and ReadyToRun output is built for one." : null;
}
