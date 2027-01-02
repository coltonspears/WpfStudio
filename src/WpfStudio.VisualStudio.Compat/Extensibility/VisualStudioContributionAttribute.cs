namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Marks what an extension adds: a class, or a property that describes a menu or a kind of file.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property, AllowMultiple = false)]
public class VisualStudioContributionAttribute : Attribute;
