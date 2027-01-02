using WpfStudio.Extensions.Analysis;

namespace Microsoft.ServiceHub.Framework.Services;

/// <summary>
/// Would tell a service what its caller may do. In WpfStudio every caller is the user of this computer.
/// </summary>
[Support(ApiSupport.Partial, "It can't be asked what a caller may do, because every caller is the user of this computer.")]
public class AuthorizationServiceClient : IDisposable
{
    internal AuthorizationServiceClient()
    {
    }

    public bool IsDisposed { get; private set; }

    public void Dispose()
    {
        IsDisposed = true;
        GC.SuppressFinalize(this);
    }
}
