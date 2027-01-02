using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The extensions that want to see commands before anyone else.
/// </summary>
public sealed class PriorityCommands : IVsRegisterPriorityCommandTarget
{
    private readonly Registrations<IOleCommandTarget> _targets = new();

    /// <summary>
    /// Who is asked, in order.
    /// </summary>
    internal IReadOnlyList<IOleCommandTarget> Targets => _targets.Items;

    /// <inheritdoc/>
    public int RegisterPriorityCommandTarget(uint dwReserved, IOleCommandTarget pCmdTrgt, out uint pdwCookie) => _targets.Add(pCmdTrgt, out pdwCookie);

    /// <inheritdoc/>
    public int UnregisterPriorityCommandTarget(uint dwCookie) => _targets.Remove(dwCookie);
}
