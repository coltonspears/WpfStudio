namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about the IDE's properties.
/// </summary>
public interface IVsShellPropertyEvents
{
    int OnShellPropertyChange(int propid, object var);
}
