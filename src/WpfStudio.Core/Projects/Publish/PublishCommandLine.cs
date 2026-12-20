using WpfStudio.Core.Tasks;

namespace WpfStudio.Core.Projects.Publish;

/// <summary>
/// The <c>dotnet publish</c> arguments for the dialog's settings. Options are passed only where the settings differ from
/// <c>baseline</c>: what the project file, or the chosen profile over it, already says. The list is what runs; the command line
/// shown in the dialog is made from the same list, so the two cannot drift apart.
/// </summary>
public static class PublishCommandLine
{
    /// <param name="baseline">What the project and the profile give with no options: the project's own values, the profile's over them.</param>
    /// <param name="profileName">The .pubxml's name without extension, or null to publish without a profile.</param>
    /// <param name="profileDirectory">The folder of the .pubxml, for a <c>PublishDir</c> written with <c>$(MSBuildThisFileDirectory)</c>.</param>
    public static IReadOnlyList<string> Arguments(PublishProjectFacts facts, PublishSettings settings, PublishSettings baseline, string? profileName, string? profileDirectory = null)
    {
        var arguments = new List<string> { "publish", facts.ProjectPath };
        // Always: dotnet publish settles the configuration before it imports a profile, so a profile's Configuration alone is not used.
        arguments.AddRange(["-c", settings.Configuration]);
        if (profileName is not null)
        {
            arguments.Add("-p:PublishProfile=" + profileName);
            // The dialog deletes old files itself, only after showing them; the publish never deletes on the profile's say-so.
            arguments.Add("-p:DeleteExistingFiles=false");
        }
        // A project with several frameworks cannot publish without one.
        if (settings.TargetFramework.Length > 0 && (facts.TargetFrameworks.Count > 1 || !Same(settings.TargetFramework, baseline.TargetFramework)))
            arguments.AddRange(["-f", settings.TargetFramework]);
        var runtimeChanged = !Same(settings.RuntimeIdentifier, baseline.RuntimeIdentifier);
        if (runtimeChanged)
        {
            if (settings.IsPortable) arguments.Add("-p:RuntimeIdentifier=");
            else arguments.AddRange(["-r", settings.RuntimeIdentifier]);
        }
        // With a runtime the SDK wants to be told which deployment is meant, so the choice is always said along with it.
        if (settings.SelfContained != baseline.SelfContained || (runtimeChanged && !settings.IsPortable))
            arguments.Add(settings.SelfContained ? "--self-contained" : "--no-self-contained");
        void Flag(string name, bool value, bool was)
        {
            if (value != was) arguments.Add($"-p:{name}={(value ? "true" : "false")}");
        }
        Flag("PublishSingleFile", settings.SingleFile, baseline.SingleFile);
        Flag("EnableCompressionInSingleFile", settings.CompressSingleFile, baseline.CompressSingleFile);
        Flag("IncludeNativeLibrariesForSelfExtract", settings.IncludeNativeLibraries, baseline.IncludeNativeLibraries);
        Flag("PublishReadyToRun", settings.ReadyToRun, baseline.ReadyToRun);
        Flag("PublishTrimmed", settings.Trimmed, baseline.Trimmed);
        if (settings.DebugSymbols != baseline.DebugSymbols) arguments.Add("-p:DebugType=" + PublishSettings.DebugTypeOf(settings.DebugSymbols));
        // Without a profile the folder is always given, so the result is read from the folder that was used; with one, only when changed.
        var folder = PublishPaths.Resolve(settings.OutputFolder, facts.ProjectDirectory, settings, profileDirectory);
        if (profileName is null || !PublishPaths.Same(folder, PublishPaths.Resolve(baseline.OutputFolder, facts.ProjectDirectory, settings, profileDirectory)))
            arguments.AddRange(["-o", folder]);
        return arguments;
    }

    /// <summary>The command as it would be typed in a Windows terminal, each argument quoted the way the program receives it.</summary>
    public static string Display(IReadOnlyList<string> arguments) => "dotnet " + string.Join(" ", arguments.Select(TaskCommandLine.QuoteForWindows));

    private static bool Same(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
}
