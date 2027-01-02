namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The Error List.
/// </summary>
public interface IVsErrorList
{
    int BringToFront();

    int ForceShowErrors();
}
