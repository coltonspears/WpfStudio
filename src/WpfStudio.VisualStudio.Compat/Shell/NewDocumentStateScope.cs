using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Says how documents open until it is disposed. Documents open on the window's thread, so that is where it is made and disposed.
/// </summary>
public class NewDocumentStateScope : IDisposable
{
    private static uint s_current;

    private readonly uint _before = s_current;

    public NewDocumentStateScope(__VSNEWDOCUMENTSTATE state, Guid reason)
        : this((uint)state)
    {
    }

    public NewDocumentStateScope(__VSNEWDOCUMENTSTATE2 state, Guid reason)
        : this((uint)state)
    {
    }

    private NewDocumentStateScope(uint state)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        s_current = state;
    }

    internal static bool IsProvisional => (s_current & (uint)__VSNEWDOCUMENTSTATE.NDS_StateMask) == (uint)__VSNEWDOCUMENTSTATE.NDS_Provisional;

    public void Dispose()
    {
        s_current = _before;
        GC.SuppressFinalize(this);
    }
}
