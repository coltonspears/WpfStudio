using System.ComponentModel.Composition;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Limits a part to a state of the IDE.
/// </summary>
[MetadataAttribute]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = true)]
public sealed class AppliesToUIContextAttribute : Attribute
{
    public AppliesToUIContextAttribute(string uiContextGuid)
    {
        UIContextGuid = uiContextGuid;
    }

    public string UIContextGuid { get; }
}
