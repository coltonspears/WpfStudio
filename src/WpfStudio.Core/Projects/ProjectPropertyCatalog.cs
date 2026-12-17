namespace WpfStudio.Core.Projects;

/// <summary>How a property is edited. Every value with a known set is a choice; only those where other values are legal can be typed into.</summary>
public enum PropertyEditor
{
    /// <summary>A fixed list.</summary>
    Choice,
    /// <summary>A list to pick from that also takes a typed value, checked by the property's rule.</summary>
    EditableChoice,
    Text,
    /// <summary>On or off. Off removes the declaration when off is the default.</summary>
    Toggle,
    /// <summary>A path to a file, picked or typed, kept relative to the project.</summary>
    File,
    Folder,
}

/// <summary>Which kind of project a property applies to.</summary>
[Flags]
public enum ProjectKinds { Sdk = 1, Legacy = 2, Both = Sdk | Legacy }

/// <summary>One entry of a property's list: what is written, and what the list shows.</summary>
public sealed record PropertyChoice(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// A property the properties page shows: its MSBuild name, the page and wording, how it is edited and checked.
/// <paramref name="DefaultLabel"/> names what applies when it is not set. <paramref name="ToggleDefault"/> is the value MSBuild uses
/// when a toggle's property is not set, so turning a toggle back to it removes the declaration. <paramref name="FileFilter"/> is the
/// file picker's filter. <paramref name="DisabledReason"/> marks a property that is shown but cannot be turned on, and why.
/// </summary>
public sealed record ProjectPropertyDescriptor(string Name, string Page, string Label, string Description, PropertyEditor Editor,
    IReadOnlyList<PropertyChoice>? Choices = null, Func<string, string?>? Validate = null, string DefaultLabel = "(default)", bool ToggleDefault = false,
    ProjectKinds AppliesTo = ProjectKinds.Both, string? FileFilter = null, string? DisabledReason = null);

/// <summary>The properties the project properties overlay offers, page by page, in the order shown.</summary>
public static class ProjectPropertyCatalog
{
    public const string ApplicationPage = "Application", BuildPage = "Build", PackagePage = "Package", PublishPage = "Publish", SigningPage = "Signing", DebugPage = "Debug";

    /// <summary>The single row that edits TargetFramework or TargetFrameworks, whichever the project uses: one framework or a semicolon list.</summary>
    public const string FrameworksRow = "TargetFramework(s)";

    private static PropertyChoice[] Choices(params (string Value, string Label)[] items) => [.. items.Select(item => new PropertyChoice(item.Value, item.Label))];
    private static readonly PropertyChoice[] YesNo = Choices(("true", "Yes"), ("false", "No"));

    public static IReadOnlyList<ProjectPropertyDescriptor> All { get; } =
    [
        // ------------------------------------------------------------------ Application
        new("OutputType", ApplicationPage, "Output type", "What the build makes: a program with a window, a console program, or a library other projects use.", PropertyEditor.Choice,
            Choices(("WinExe", "Windows application"), ("Exe", "Console application"), ("Library", "Class library")), DefaultLabel: "(default: class library)"),
        new(FrameworksRow, ApplicationPage, "Target framework", "The .NET version the project builds for. Several, separated by semicolons, build it once for each.", PropertyEditor.EditableChoice,
            Validate: ProjectPropertyRules.TargetFrameworks, AppliesTo: ProjectKinds.Sdk),
        new("TargetFrameworkVersion", ApplicationPage, "Target framework", "The .NET Framework version the project builds for. Its targeting pack must be installed.", PropertyEditor.EditableChoice,
            Validate: ProjectPropertyRules.TargetFrameworkVersion, AppliesTo: ProjectKinds.Legacy),
        new("UseWPF", ApplicationPage, "Use WPF", "Reference WPF and compile XAML pages. Needs a -windows target framework.", PropertyEditor.Toggle, AppliesTo: ProjectKinds.Sdk),
        new("UseWindowsForms", ApplicationPage, "Use Windows Forms", "Reference Windows Forms. Needs a -windows target framework.", PropertyEditor.Toggle, AppliesTo: ProjectKinds.Sdk),
        new("AssemblyName", ApplicationPage, "Assembly name", "The name of the built file, without .exe or .dll. Defaults to the project file's name.", PropertyEditor.Text,
            Validate: ProjectPropertyRules.AssemblyName, DefaultLabel: "Project name"),
        new("RootNamespace", ApplicationPage, "Default namespace", "The namespace new files start in, and the prefix of embedded resource names.", PropertyEditor.Text,
            Validate: ProjectPropertyRules.Namespace, DefaultLabel: "Project name"),
        new("StartupObject", ApplicationPage, "Startup object", "The type whose Main method starts the program, when more than one has one.", PropertyEditor.EditableChoice,
            Validate: ProjectPropertyRules.TypeName, DefaultLabel: "(not set)"),
        new("ApplicationIcon", ApplicationPage, "Application icon", "The icon File Explorer and the taskbar show for the program.", PropertyEditor.File,
            Validate: ProjectPropertyRules.FileWithExtension(".ico"), FileFilter: "Icons (*.ico)|*.ico", DefaultLabel: "(none)"),
        new("ApplicationManifest", ApplicationPage, "Application manifest", "Declares DPI awareness, the Windows versions supported and the privileges the program asks for.", PropertyEditor.File,
            Validate: ProjectPropertyRules.FileWithExtension(".manifest", ".xml"), FileFilter: "Manifests (*.manifest)|*.manifest|All files (*.*)|*.*", DefaultLabel: "(default)"),
        new("SupportedOSPlatformVersion", ApplicationPage, "Minimum Windows version", "The oldest Windows the program says it runs on. The analyzer warns about APIs newer than this.", PropertyEditor.Choice,
            [.. TargetFrameworkCatalog.WindowsVersions.Select(version => new PropertyChoice(version, version))], AppliesTo: ProjectKinds.Sdk),
        new("TargetPlatformMinVersion", ApplicationPage, "Target platform minimum version", "The oldest Windows SDK version the project's Windows API references may need.", PropertyEditor.Choice,
            [.. TargetFrameworkCatalog.WindowsVersions.Select(version => new PropertyChoice(version, version))], AppliesTo: ProjectKinds.Sdk),

        // ------------------------------------------------------------------ Build
        new("Nullable", BuildPage, "Nullable reference types", "Whether the compiler tracks which references can be null and warns where one might be.", PropertyEditor.Choice,
            Choices(("enable", "Enable"), ("disable", "Disable"), ("warnings", "Warnings only"), ("annotations", "Annotations only")), DefaultLabel: "(default: disable)"),
        new("LangVersion", BuildPage, "Language version", "The C# version the compiler accepts. The default is the newest the target framework supports.", PropertyEditor.Choice,
            DefaultLabel: "(default for the framework)"),
        new("ImplicitUsings", BuildPage, "Implicit global usings", "Adds the common namespaces (System, System.Linq, …) to every file.", PropertyEditor.Choice,
            Choices(("enable", "Enable"), ("disable", "Disable")), DefaultLabel: "(default: disable)", AppliesTo: ProjectKinds.Sdk),
        new("TreatWarningsAsErrors", BuildPage, "Treat warnings as errors", "A build with any warning fails.", PropertyEditor.Toggle),
        new("WarningLevel", BuildPage, "Warning level", "How many kinds of warnings the compiler reports. Higher levels add the warnings of newer C# versions.", PropertyEditor.Choice,
            Choices(("0", "0: none"), ("1", "1"), ("2", "2"), ("3", "3"), ("4", "4"), ("5", "5"), ("6", "6"), ("7", "7"), ("8", "8"), ("9", "9"), ("9999", "9999: all"))),
        new("NoWarn", BuildPage, "Suppress warnings", "Warning codes the build does not report, separated by semicolons, such as CS1591;NU1701.", PropertyEditor.Text,
            Validate: ProjectPropertyRules.WarningList, DefaultLabel: "(none)"),
        new("PlatformTarget", BuildPage, "Platform target", "The processor the program runs as. Any CPU runs as 64-bit on 64-bit Windows.", PropertyEditor.Choice,
            Choices(("AnyCPU", "Any CPU"), ("x86", "x86"), ("x64", "x64"), ("ARM64", "ARM64")), DefaultLabel: "(default: Any CPU)"),
        new("Prefer32Bit", BuildPage, "Prefer 32-bit", "Runs an Any CPU program as 32-bit even on 64-bit Windows. .NET Framework programs only.", PropertyEditor.Choice, YesNo),
        new("AllowUnsafeBlocks", BuildPage, "Allow unsafe code", "Lets code use pointers inside unsafe blocks.", PropertyEditor.Toggle),
        new("Optimize", BuildPage, "Optimize code", "Smaller, faster code that is harder to step through. Usually on for Release only.", PropertyEditor.Choice, YesNo, DefaultLabel: "(default for the configuration)"),
        new("DebugType", BuildPage, "Debug symbols", "How the build writes the information a debugger and stack traces use.", PropertyEditor.Choice,
            Choices(("portable", "Portable PDB file"), ("embedded", "Embedded in the assembly"), ("full", "Full PDB (Windows only)"), ("pdbonly", "PDB only"), ("none", "None")), DefaultLabel: "(default: portable)"),
        new("GenerateDocumentationFile", BuildPage, "Generate documentation file", "Writes the XML doc comments to a file beside the assembly, for IntelliSense in other projects.", PropertyEditor.Toggle),
        new("Deterministic", BuildPage, "Deterministic", "The same source always builds to the same bytes. Turn off to use * in AssemblyVersion.", PropertyEditor.Toggle, ToggleDefault: true),
        new("OutputPath", BuildPage, "Output path", "Where the build writes its output, relative to the project.", PropertyEditor.Folder,
            Validate: ProjectPropertyRules.FolderPath, DefaultLabel: @"(default: bin\<configuration>\)"),

        // ------------------------------------------------------------------ Package and version
        new("Version", PackagePage, "Version", "The product and package version, such as 1.2.0 or 1.2.0-beta.1. File and assembly versions follow it unless set.", PropertyEditor.Text,
            Validate: ProjectPropertyRules.Version, DefaultLabel: "1.0.0", AppliesTo: ProjectKinds.Sdk),
        new("AssemblyVersion", PackagePage, "Assembly version", "The version other assemblies bind to.", PropertyEditor.Text, Validate: ProjectPropertyRules.AssemblyVersion, AppliesTo: ProjectKinds.Sdk),
        new("FileVersion", PackagePage, "File version", "The version File Explorer shows in the file's properties.", PropertyEditor.Text, Validate: ProjectPropertyRules.FileVersion, AppliesTo: ProjectKinds.Sdk),
        new("Company", PackagePage, "Company", "Shown in the file's properties.", PropertyEditor.Text, Validate: ProjectPropertyRules.Text, AppliesTo: ProjectKinds.Sdk),
        new("Product", PackagePage, "Product", "The product name shown in the file's properties.", PropertyEditor.Text, Validate: ProjectPropertyRules.Text, AppliesTo: ProjectKinds.Sdk),
        new("Authors", PackagePage, "Authors", "The package's authors, separated by commas.", PropertyEditor.Text, Validate: ProjectPropertyRules.Text, AppliesTo: ProjectKinds.Sdk),
        new("Description", PackagePage, "Description", "What the package or program is for.", PropertyEditor.Text, Validate: ProjectPropertyRules.Text, AppliesTo: ProjectKinds.Sdk),
        new("Copyright", PackagePage, "Copyright", "Shown in the file's properties and the package.", PropertyEditor.Text, Validate: ProjectPropertyRules.Text, AppliesTo: ProjectKinds.Sdk),
        new("GeneratePackageOnBuild", PackagePage, "Generate package on build", "Every build also makes a NuGet package.", PropertyEditor.Toggle, AppliesTo: ProjectKinds.Sdk),
        new("PackageId", PackagePage, "Package id", "The package's name on a NuGet feed. Defaults to the assembly name.", PropertyEditor.Text, Validate: ProjectPropertyRules.PackageId, AppliesTo: ProjectKinds.Sdk),
        new("PackageLicenseExpression", PackagePage, "License", "The package's license as an SPDX expression, such as MIT.", PropertyEditor.EditableChoice,
            [.. new[] { "MIT", "Apache-2.0", "BSD-3-Clause", "BSD-2-Clause", "GPL-3.0-only", "GPL-3.0-or-later", "LGPL-3.0-only", "MPL-2.0", "MS-PL", "Unlicense" }.Select(id => new PropertyChoice(id, id))],
            Validate: ProjectPropertyRules.Text, DefaultLabel: "(none)", AppliesTo: ProjectKinds.Sdk),
        new("RepositoryUrl", PackagePage, "Repository URL", "Where the source is, for the package's page.", PropertyEditor.Text, Validate: ProjectPropertyRules.Url, AppliesTo: ProjectKinds.Sdk),

        // ------------------------------------------------------------------ Publish
        new("RuntimeIdentifier", PublishPage, "Target runtime", "The Windows and processor the published program is for.", PropertyEditor.Choice,
            Choices(("win-x64", "Windows x64"), ("win-x86", "Windows x86"), ("win-arm64", "Windows ARM64")), DefaultLabel: "(portable)", AppliesTo: ProjectKinds.Sdk),
        new("SelfContained", PublishPage, "Self-contained", "Includes the .NET runtime, so the program runs where .NET is not installed. Needs a target runtime.", PropertyEditor.Toggle, AppliesTo: ProjectKinds.Sdk),
        new("PublishSingleFile", PublishPage, "Single file", "Bundles the program and its libraries into one .exe. Needs a target runtime.", PropertyEditor.Toggle, AppliesTo: ProjectKinds.Sdk),
        new("PublishReadyToRun", PublishPage, "ReadyToRun", "Compiles ahead of time for a faster start, at the cost of a larger output. Needs a target runtime.", PropertyEditor.Toggle, AppliesTo: ProjectKinds.Sdk),
        new("PublishTrimmed", PublishPage, "Trim unused code", "Removes code the program does not use.", PropertyEditor.Toggle, AppliesTo: ProjectKinds.Sdk,
            DisabledReason: "WPF does not support trimming: it finds types through XAML and reflection, which trimming cannot see."),

        // ------------------------------------------------------------------ Signing
        new("SignAssembly", SigningPage, "Sign the assembly", "Gives the assembly a strong name, which some hosts and the GAC require.", PropertyEditor.Toggle),
        new("AssemblyOriginatorKeyFile", SigningPage, "Strong name key file", "The .snk key file that signs the assembly, relative to the project.", PropertyEditor.File,
            Validate: ProjectPropertyRules.FileWithExtension(".snk", ".pfx"), FileFilter: "Strong name keys (*.snk;*.pfx)|*.snk;*.pfx", DefaultLabel: "(none)"),
        new("DelaySign", SigningPage, "Delay sign only", "Reserves space for the signature without signing, for a key whose private part is kept elsewhere.", PropertyEditor.Toggle),
    ];

    public static IReadOnlyList<string> Pages { get; } = [ApplicationPage, BuildPage, PackagePage, PublishPage, SigningPage];

    public static IEnumerable<ProjectPropertyDescriptor> For(bool isSdkStyle) =>
        All.Where(descriptor => descriptor.AppliesTo.HasFlag(isSdkStyle ? ProjectKinds.Sdk : ProjectKinds.Legacy));

    /// <summary>
    /// The property changes that set the target framework row: one framework goes in TargetFramework, several in
    /// TargetFrameworks, and the other of the two is removed so the project does not declare both.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> FrameworkChanges(string value)
    {
        var frameworks = TargetFrameworkCatalog.Split(value);
        return frameworks.Count > 1
            ? new Dictionary<string, string?> { ["TargetFramework"] = null, ["TargetFrameworks"] = TargetFrameworkCatalog.Join(frameworks) }
            : new Dictionary<string, string?> { ["TargetFrameworks"] = null, ["TargetFramework"] = frameworks.FirstOrDefault() };
    }

    /// <summary>
    /// What the target framework row shows: TargetFrameworks when the project declares it, otherwise TargetFramework. A
    /// TargetFrameworks from Directory.Build.props decides the frameworks whatever the project sets, and only the project file
    /// can override it, so the row is then shown read-only.
    /// </summary>
    public static ProjectPropertyValue ReadFrameworks(ProjectPropertyDocument document)
    {
        var plural = document.Read("TargetFrameworks");
        var single = document.Read("TargetFramework");
        if (plural.Source == PropertySource.Inherited)
            return plural with
            {
                Name = FrameworksRow, Source = PropertySource.Conditioned,
                Note = $"TargetFrameworks is set in {document.Inherited?.Path ?? "Directory.Build.props"}, which decides the frameworks for this project. Change it there, or override it in the project file.",
            };
        if (plural.Source != PropertySource.NotSet && !(plural.Source == PropertySource.Inherited && single.Source == PropertySource.Project)) return plural with { Name = FrameworksRow };
        return single with { Name = FrameworksRow };
    }
}
