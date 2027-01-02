using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// The settings of the IDE and its extensions, each with a name of its own.
/// </summary>
[Guid("2F26E586-2B51-40ED-8A5D-7D83AB877C0F")]
public interface ISettingsManager
{
    ISettingsReader GetReader();

    ISettingsWriter GetWriter(string callerName);

    ISettingsWriter GetWriter(string callerName, Guid eventSource);
}
