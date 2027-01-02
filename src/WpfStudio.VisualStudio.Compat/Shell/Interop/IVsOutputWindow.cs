namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The panes of the Output window.
/// </summary>
public interface IVsOutputWindow
{
    int GetPane(ref Guid rguidPane, out IVsOutputWindowPane ppPane);

    int CreatePane(ref Guid rguidPane, string pszPaneName, int fInitVisible, int fClearWithSolution);

    int DeletePane(ref Guid rguidPane);
}
