namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Something that projects can do.
/// </summary>
public readonly struct ProjectCapability : IEquatable<ProjectCapability>
{
    private readonly string _name;

    internal ProjectCapability(string name)
    {
        _name = name;
    }

    /// <summary>
    /// One that isn't in the list.
    /// </summary>
    /// <param name="name">Its name.</param>
    public static ProjectCapability Custom(string name) => new(name);

    public static ProjectCapability AllTargetOutputGroups => new("AllTargetOutputGroups");

    public static ProjectCapability AppDesigner => new("AppDesigner");

    public static ProjectCapability AssemblyReferences => new("AssemblyReferences");

    public static ProjectCapability BuildWindowsDesktopTarget => new("BuildWindowsDesktopTarget");

    public static ProjectCapability COMReferences => new("COMReferences");

    public static ProjectCapability Cordova => new("Cordova");

    public static ProjectCapability CPS => new("CPS");

    public static ProjectCapability CSharp => new("CSharp");

    public static ProjectCapability DeclaredSourceItems => new("DeclaredSourceItems");

    public static ProjectCapability DependenciesTree => new("DependenciesTree");

    public static ProjectCapability DeploymentProject => new("DeploymentProject");

    public static ProjectCapability EditAndContinue => new("EditAndContinue");

    public static ProjectCapability FabricApplication => new("FabricApplication");

    public static ProjectCapability FileSystemBasedCordovaProject => new("FileSystemBasedCordovaProject");

    public static ProjectCapability FolderPublish => new("FolderPublish");

    public static ProjectCapability HandlesOwnReload => new("HandlesOwnReload");

    public static ProjectCapability HostSetActiveProjectConfiguration => new("HostSetActiveProjectConfiguration");

    public static ProjectCapability JavaScript => new("JavaScript");

    public static ProjectCapability JavaScriptProject => new("JavaScriptProject");

    public static ProjectCapability JavaScriptUAPProject => new("JavaScriptUAPProject");

    public static ProjectCapability JavaScriptWindowsAppContainerProject => new("JavaScriptWindowsAppContainerProject");

    public static ProjectCapability JavaScriptWindowsPhoneProject => new("JavaScriptWindowsPhoneProject");

    public static ProjectCapability JavaScriptWJProject => new("JavaScriptWJProject");

    public static ProjectCapability LaunchProfiles => new("LaunchProfiles");

    public static ProjectCapability LSJavaScript_v45 => new("LSJavaScript_v45");

    public static ProjectCapability Managed => new("Managed");

    public static ProjectCapability MultiTarget => new("MultiTarget");

    public static ProjectCapability NestedProjects => new("NestedProjects");

    public static ProjectCapability NoGeneralDependentFileIcon => new("NoGeneralDependentFileIcon");

    public static ProjectCapability NotLoadedWithIDEIntegration => new("NotLoadedWithIDEIntegration");

    public static ProjectCapability OpenProjectFile => new("OpenProjectFile");

    public static ProjectCapability OutputGroups => new("OutputGroups");

    public static ProjectCapability PackageReferences => new("PackageReferences");

    public static ProjectCapability PerPlatformCompilation => new("PerPlatformCompilation");

    public static ProjectCapability ProjectConfigurationsDeclaredAsItems => new("ProjectConfigurationsDeclaredAsItems");

    public static ProjectCapability ProjectConfigurationsInferredFromUsage => new("ProjectConfigurationsInferredFromUsage");

    public static ProjectCapability ProjectReferences => new("ProjectReferences");

    public static ProjectCapability ReferenceManagerAssemblies => new("ReferenceManagerAssemblies");

    public static ProjectCapability ReferenceManagerBrowse => new("ReferenceManagerBrowse");

    public static ProjectCapability ReferenceManagerCOM => new("ReferenceManagerCOM");

    public static ProjectCapability ReferenceManagerProjects => new("ReferenceManagerProjects");

    public static ProjectCapability ReferenceManagerSharedProjects => new("ReferenceManagerSharedProjects");

    public static ProjectCapability ReferenceManagerWinRT => new("ReferenceManagerWinRT");

    public static ProjectCapability RenameNearbySimilarlyNamedImportsWithProject => new("RenameNearbySimilarlyNamedImportsWithProject");

    public static ProjectCapability RunningInVisualStudio => new("RunningInVisualStudio");

    public static ProjectCapability SDKReferences => new("SDKReferences");

    public static ProjectCapability SharedAssetsProject => new("SharedAssetsProject");

    public static ProjectCapability SharedImports => new("SharedImports");

    public static ProjectCapability SharedProjectReferences => new("SharedProjectReferences");

    public static ProjectCapability SingleFileGenerators => new("SingleFileGenerators");

    public static ProjectCapability SourceItemsFromImports => new("SourceItemsFromImports");

    public static ProjectCapability TestContainer => new("TestContainer");

    public static ProjectCapability TypeScript => new("TypeScript");

    public static ProjectCapability UseFileGlobs => new("UseFileGlobs");

    public static ProjectCapability UserSourceItems => new("UserSourceItems");

    public static ProjectCapability VB => new("VB");

    public static ProjectCapability VisualC => new("VisualC");

    public static ProjectCapability VisualStudioWellKnownOutputGroups => new("VisualStudioWellKnownOutputGroups");

    public static ProjectCapability WindowsXaml => new("WindowsXaml");

    public static ProjectCapability WindowsXamlCodeBehind => new("WindowsXamlCodeBehind");

    public static ProjectCapability WindowsXamlPage => new("WindowsXamlPage");

    public static ProjectCapability WindowsXamlResourceDictionary => new("WindowsXamlResourceDictionary");

    public static ProjectCapability WindowsXamlUserControl => new("WindowsXamlUserControl");

    public static ProjectCapability WinRTReferences => new("WinRTReferences");

    public static implicit operator string(ProjectCapability value) => value.ToString();

    public static implicit operator ProjectCapability(string name) => new(name);

    public static bool operator ==(ProjectCapability left, ProjectCapability right) => left.Equals(right);

    public static bool operator !=(ProjectCapability left, ProjectCapability right) => !left.Equals(right);

    public bool Equals(ProjectCapability other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is ProjectCapability other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";
}
