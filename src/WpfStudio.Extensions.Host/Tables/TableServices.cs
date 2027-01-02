using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// The Error List as a service.
/// </summary>
/// <param name="list">The Error List.</param>
internal sealed class TableServices(ErrorList list) : IServiceSource
{
    /// <inheritdoc/>
    public IEnumerable<ProvidedService> Services { get; } = [new([typeof(SVsErrorList), typeof(IVsErrorList), typeof(IErrorList)], () => list)];
}
