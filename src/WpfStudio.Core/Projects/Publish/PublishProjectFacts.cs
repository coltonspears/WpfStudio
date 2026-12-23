using WpfStudio.Core.IO;

namespace WpfStudio.Core.Projects.Publish;

/// <summary>
/// What the publish rules need to know about a project, read from its project file (and Directory.Build.props): whether it is
/// WPF or Windows Forms, its frameworks, and the publish properties it sets itself. <see cref="Baseline"/> is what
/// <c>dotnet publish</c> does for this project with no options, so the dialog passes only what differs from it.
/// </summary>
public sealed record PublishProjectFacts(
    string ProjectPath,
    string Name,
    bool IsSdkStyle,
    bool UsesWpf,
    bool UsesWindowsForms,
    IReadOnlyList<string> TargetFrameworks,
    string AssemblyName,
    PublishSettings Baseline)
{
    public string ProjectDirectory => Path.GetDirectoryName(ProjectPath) ?? "";

    /// <summary>Reads the project file; a file that cannot be read gives facts that refuse to publish, with the reason.</summary>
    public static PublishProjectFacts Read(string projectPath)
    {
        projectPath = Path.GetFullPath(projectPath);
        var text = SharedFile.ReadAllText(projectPath);
        return FromText(projectPath, text, InheritedProperties.Find(Path.GetDirectoryName(projectPath)!));
    }

    public static PublishProjectFacts FromText(string projectPath, string text, InheritedProperties? inherited = null)
    {
        var document = ProjectPropertyDocument.Parse(text, inherited);
        // A value under a condition depends on the configuration; the rules only trust what applies to every build.
        string? Value(string name) => document.Read(name) is { Source: PropertySource.Project or PropertySource.Inherited or PropertySource.Complex, Value: { Length: > 0 } value } ? value : null;
        bool Flag(string name) => string.Equals(Value(name), "true", StringComparison.OrdinalIgnoreCase);
        var frameworks = Value("TargetFrameworks") is { } many ? TargetFrameworkCatalog.Split(many) : Value("TargetFramework") is { } one ? [one] : [];
        var name = Path.GetFileNameWithoutExtension(projectPath);
        var framework = frameworks.FirstOrDefault() ?? "";
        var runtime = Value("RuntimeIdentifier") ?? "";
        var defaults = PublishSettings.SdkDefaults(framework);
        var baseline = defaults with
        {
            SelfContained = Flag("SelfContained"),
            RuntimeIdentifier = runtime,
            SingleFile = Flag("PublishSingleFile"),
            CompressSingleFile = Flag("EnableCompressionInSingleFile"),
            ReadyToRun = Flag("PublishReadyToRun"),
            Trimmed = Flag("PublishTrimmed"),
            IncludeNativeLibraries = Flag("IncludeNativeLibrariesForSelfExtract"),
            DebugSymbols = PublishSettings.SymbolsOf(Value("DebugType")) ?? PublishDebugSymbols.Separate,
        };
        baseline = baseline with { OutputFolder = baseline.DefaultOutputFolder() };
        return new(projectPath, name, document.IsSdkStyle, Flag("UseWPF"), Flag("UseWindowsForms"), frameworks, Value("AssemblyName") ?? name, baseline);
    }
}
