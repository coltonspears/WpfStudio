namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Says for which files something in editors is.
/// </summary>
public sealed record TextViewExtensionConfiguration
{
    public DocumentFilter[] AppliesTo { get; set; }
}
