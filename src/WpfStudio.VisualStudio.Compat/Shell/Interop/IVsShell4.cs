using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More of the IDE: restarting.
/// </summary>
[Support(ApiSupport.Unsupported, "An extension can't restart WpfStudio.")]
public interface IVsShell4
{
    int Restart(uint rebootType);
}
