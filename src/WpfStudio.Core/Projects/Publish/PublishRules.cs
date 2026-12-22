namespace WpfStudio.Core.Projects.Publish;

/// <summary>A control of the Publish dialog, so a problem can be shown next to the control it is about.</summary>
public enum PublishField { Project, Profile, Configuration, TargetFramework, Deployment, Runtime, SingleFile, CompressSingleFile, ReadyToRun, Trim, NativeLibraries, DebugSymbols, OutputFolder }

/// <summary>Why a choice cannot be published, said next to the control it is about.</summary>
public sealed record PublishProblem(PublishField Field, string Reason);

/// <summary>
/// The combinations <c>dotnet publish</c> refuses, as rules the dialog applies before anything runs: each option is either
/// available or unavailable with the reason. <see cref="Adjust"/> keeps a choice valid as other options change, and says when
/// it changed something the user did not touch; <see cref="Check"/> lists what is still wrong.
/// </summary>
public static class PublishRules
{
    public const string WpfTrimming = "WPF does not support trimming";
    public const string WindowsFormsTrimming = "Windows Forms does not support trimming";

    /// <summary>Null when the option can be turned on for these settings, otherwise why not.</summary>
    public static string? Unavailable(PublishField field, PublishSettings settings, PublishProjectFacts facts)
    {
        var framework = PublishFramework.Parse(settings.TargetFramework);
        var netFramework = framework is { IsNetFramework: true };
        return field switch
        {
            PublishField.Deployment when netFramework => "A .NET Framework program runs on the .NET Framework installed with Windows, so it cannot be self-contained",
            PublishField.SingleFile when netFramework => "A .NET Framework program cannot be published as a single file",
            PublishField.SingleFile when framework is { } f && !f.IsNetAtLeast(3) => "A single file needs .NET Core 3.0 or later",
            PublishField.CompressSingleFile when !settings.SingleFile => "Only a single file can be compressed",
            PublishField.CompressSingleFile when !settings.SelfContained => "Compression needs self-contained output",
            PublishField.CompressSingleFile when framework is { } f && !f.IsNetAtLeast(6) => "Compression needs .NET 6 or later",
            PublishField.ReadyToRun when netFramework => "ReadyToRun is for .NET, not .NET Framework",
            PublishField.ReadyToRun when settings.IsPortable => "ReadyToRun compiles for one runtime: choose a target runtime",
            PublishField.Trim when facts.UsesWpf => WpfTrimming,
            PublishField.Trim when facts.UsesWindowsForms => WindowsFormsTrimming,
            PublishField.Trim when netFramework => "Trimming is for .NET, not .NET Framework",
            PublishField.Trim when framework is { } f && !f.IsNetAtLeast(6) => "Trimming needs .NET 6 or later",
            PublishField.Trim when !settings.SelfContained => "Trimming needs self-contained output",
            PublishField.NativeLibraries when !settings.SingleFile => "Only applies to a single file",
            _ => null,
        };
    }

    /// <summary>The runtimes to offer: Portable only for framework-dependent output that is not a single file.</summary>
    public static IReadOnlyList<string> RuntimeChoices(PublishSettings settings) =>
        settings.SelfContained || settings.SingleFile ? PublishRuntimes.Windows : [PublishRuntimes.Portable, .. PublishRuntimes.Windows];

    /// <summary>
    /// The settings made valid after a change: options that are no longer available are turned off, and output that needs a
    /// runtime gets win-x64 when it was portable. The notice says what changed besides the user's own choice, or is null.
    /// </summary>
    public static (PublishSettings Settings, string? Notice) Adjust(PublishSettings settings, PublishProjectFacts facts)
    {
        var notices = new List<string>();
        if (settings.SelfContained && Unavailable(PublishField.Deployment, settings, facts) is not null) settings = settings with { SelfContained = false };
        if (settings.SingleFile && Unavailable(PublishField.SingleFile, settings, facts) is not null) settings = settings with { SingleFile = false };
        if (settings.IsPortable && (settings.SelfContained || settings.SingleFile))
        {
            settings = settings with { RuntimeIdentifier = PublishRuntimes.WindowsX64 };
            notices.Add((settings.SingleFile ? "A single file" : "Self-contained output") + " is built for one runtime, so the target runtime is now win-x64.");
        }
        if (settings.Trimmed && Unavailable(PublishField.Trim, settings, facts) is { } trim)
        {
            settings = settings with { Trimmed = false };
            notices.Add($"Trimming was turned off: {trim}.");
        }
        if (settings.CompressSingleFile && Unavailable(PublishField.CompressSingleFile, settings, facts) is not null) settings = settings with { CompressSingleFile = false };
        if (settings.IncludeNativeLibraries && Unavailable(PublishField.NativeLibraries, settings, facts) is not null) settings = settings with { IncludeNativeLibraries = false };
        if (settings.ReadyToRun && Unavailable(PublishField.ReadyToRun, settings, facts) is { } readyToRun)
        {
            settings = settings with { ReadyToRun = false };
            notices.Add($"ReadyToRun was turned off: {readyToRun}.");
        }
        return (settings, notices.Count == 0 ? null : string.Join(" ", notices));
    }

    /// <summary>Everything that keeps these settings from being published, each with the control it is about. Empty when they can be.</summary>
    public static IReadOnlyList<PublishProblem> Check(PublishSettings settings, PublishProjectFacts facts, string? profileDirectory = null)
    {
        var problems = new List<PublishProblem>();
        void Add(PublishField field, string reason) => problems.Add(new(field, reason));
        if (!facts.IsSdkStyle) Add(PublishField.Project, "Only SDK-style projects can be published here. Use Visual Studio for a legacy project file.");
        if (string.IsNullOrWhiteSpace(settings.Configuration)) Add(PublishField.Configuration, "Choose a configuration");
        if (settings.TargetFramework.Length == 0 && facts.TargetFrameworks.Count > 1) Add(PublishField.TargetFramework, "The project has several target frameworks: choose the one to publish");
        else if (settings.TargetFramework.Length > 0 && facts.TargetFrameworks.Count > 0 && !facts.TargetFrameworks.Contains(settings.TargetFramework, StringComparer.OrdinalIgnoreCase))
            Add(PublishField.TargetFramework, $"The project does not target {settings.TargetFramework}");
        if (!settings.IsPortable && !PublishRuntimes.Windows.Contains(settings.RuntimeIdentifier, StringComparer.OrdinalIgnoreCase))
            Add(PublishField.Runtime, $"{settings.RuntimeIdentifier} is not a runtime this dialog publishes for: choose a Windows runtime");
        if (settings.SelfContained && Unavailable(PublishField.Deployment, settings, facts) is { } deployment) Add(PublishField.Deployment, deployment);
        if (settings.IsPortable && settings.SelfContained) Add(PublishField.Runtime, "Self-contained output is built for one runtime: choose a target runtime");
        if (settings.IsPortable && settings.SingleFile) Add(PublishField.Runtime, "A single file is built for one runtime: choose a target runtime");
        foreach (var (field, on) in new[]
        {
            (PublishField.SingleFile, settings.SingleFile), (PublishField.CompressSingleFile, settings.CompressSingleFile), (PublishField.ReadyToRun, settings.ReadyToRun),
            (PublishField.Trim, settings.Trimmed), (PublishField.NativeLibraries, settings.IncludeNativeLibraries),
        })
            if (on && Unavailable(field, settings, facts) is { } reason) Add(field, reason);
        if (OutputFolderProblem(settings.OutputFolder, facts.ProjectDirectory, settings, profileDirectory) is { } folder) Add(PublishField.OutputFolder, folder);
        return problems;
    }

    /// <summary>Null when <paramref name="folder"/> can receive the output, otherwise why not. <paramref name="settings"/> and
    /// <paramref name="profileDirectory"/> fill in the MSBuild properties a profile's folder may use.</summary>
    public static string? OutputFolderProblem(string folder, string projectDirectory, PublishSettings? settings = null, string? profileDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(folder)) return "Choose an output folder";
        if (folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || folder.Contains('"', StringComparison.Ordinal)) return "The output folder holds characters a path cannot have";
        string full;
        try
        {
            full = PublishPaths.Resolve(folder, projectDirectory, settings, profileDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "The output folder is not a valid path";
        }
        if (full.Contains("$(", StringComparison.Ordinal)) return "The output folder uses an MSBuild property this dialog cannot work out: write the folder in full";
        if (PublishPaths.Same(full, projectDirectory)) return "Publishing into the project folder would mix the output with your sources: choose a folder under it, such as bin\\publish";
        return null;
    }
}
