namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Something a package contributes, as its manifest lists it.
/// </summary>
/// <param name="Type">What it is, such as <c>Microsoft.VisualStudio.VsPackage</c>.</param>
/// <param name="Path">The file or folder in the package. Empty when the manifest doesn't name one.</param>
public sealed record VsixAsset(string Type, string Path)
{
    /// <summary>
    /// The registration file of a package.
    /// </summary>
    public const string PackageType = "Microsoft.VisualStudio.VsPackage";

    /// <summary>
    /// An assembly whose exported parts Visual Studio collects.
    /// </summary>
    public const string MefComponentType = "Microsoft.VisualStudio.MefComponent";

    /// <summary>
    /// An assembly whose exported parts say something above declarations.
    /// </summary>
    public const string CodeLensComponentType = "Microsoft.VisualStudio.CodeLensComponent";

    /// <summary>
    /// An assembly with Roslyn analyzers or code fixes.
    /// </summary>
    public const string AnalyzerType = "Microsoft.VisualStudio.Analyzer";

    /// <summary>
    /// A folder with project templates.
    /// </summary>
    public const string ProjectTemplateType = "Microsoft.VisualStudio.ProjectTemplate";

    /// <summary>
    /// A folder with item templates.
    /// </summary>
    public const string ItemTemplateType = "Microsoft.VisualStudio.ItemTemplate";

    /// <summary>
    /// An assembly with an extension that is made for WpfStudio.
    /// </summary>
    public const string StudioType = "WpfStudio.Extension";

    /// <summary>
    /// Whether it is an assembly with exported parts.
    /// </summary>
    public bool HasParts => IsOfType(MefComponentType) || IsOfType(CodeLensComponentType);

    /// <summary>
    /// Whether this asset has the given type. Case doesn't matter.
    /// </summary>
    public bool IsOfType(string type) => Type.Equals(type, StringComparison.OrdinalIgnoreCase);
}
