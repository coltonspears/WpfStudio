using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Threading;

namespace Microsoft.VisualStudio.Language.CodeLens.Remoting;

/// <summary>
/// What an extension says about one declaration.
/// </summary>
/// <remarks>
/// Each version of the SDK has one pair of these methods only, so the other pair is there by itself.
/// </remarks>
public interface IAsyncCodeLensDataPoint
{
    /// <summary>
    /// Raised when it would say something else now.
    /// </summary>
    event AsyncEventHandler InvalidatedAsync;

    /// <summary>
    /// The declaration.
    /// </summary>
    CodeLensDescriptor Descriptor { get; }

    /// <summary>
    /// Finds the text above the declaration.
    /// </summary>
    /// <param name="token">Stops the search.</param>
    Task<CodeLensDataPointDescriptor?> GetDataAsync(CancellationToken token) => GetDataAsync(CodeLensDescriptorContext.None, token);

    /// <summary>
    /// Finds the text above the declaration.
    /// </summary>
    /// <param name="descriptorContext">Where the declaration is.</param>
    /// <param name="token">Stops the search.</param>
    Task<CodeLensDataPointDescriptor?> GetDataAsync(CodeLensDescriptorContext descriptorContext, CancellationToken token) => GetDataAsync(token);

    /// <summary>
    /// Finds what shows after a click on the text.
    /// </summary>
    /// <param name="token">Stops the search.</param>
    Task<CodeLensDetailsDescriptor?> GetDetailsAsync(CancellationToken token) => GetDetailsAsync(CodeLensDescriptorContext.None, token);

    /// <summary>
    /// Finds what shows after a click on the text.
    /// </summary>
    /// <param name="descriptorContext">Where the declaration is.</param>
    /// <param name="token">Stops the search.</param>
    Task<CodeLensDetailsDescriptor?> GetDetailsAsync(CodeLensDescriptorContext descriptorContext, CancellationToken token) => GetDetailsAsync(token);
}
