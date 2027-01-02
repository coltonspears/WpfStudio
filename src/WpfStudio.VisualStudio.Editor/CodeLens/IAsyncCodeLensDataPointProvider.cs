using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.VisualStudio.Language.CodeLens.Remoting;

/// <summary>
/// An extension that says something about declarations.
/// </summary>
/// <remarks>
/// Each version of the SDK has one pair of these methods only, so the other pair is there by itself.
/// </remarks>
public interface IAsyncCodeLensDataPointProvider
{
    /// <summary>
    /// Whether it says anything about a declaration.
    /// </summary>
    /// <param name="descriptor">The declaration.</param>
    /// <param name="token">Stops the search.</param>
    Task<bool> CanCreateDataPointAsync(CodeLensDescriptor descriptor, CancellationToken token) => CanCreateDataPointAsync(descriptor, CodeLensDescriptorContext.None, token);

    /// <summary>
    /// Whether it says anything about a declaration.
    /// </summary>
    /// <param name="descriptor">The declaration.</param>
    /// <param name="descriptorContext">Where the declaration is.</param>
    /// <param name="token">Stops the search.</param>
    Task<bool> CanCreateDataPointAsync(CodeLensDescriptor descriptor, CodeLensDescriptorContext descriptorContext, CancellationToken token) =>
        CanCreateDataPointAsync(descriptor, token);

    /// <summary>
    /// Begins to follow a declaration.
    /// </summary>
    /// <param name="descriptor">The declaration.</param>
    /// <param name="token">Stops the search.</param>
    Task<IAsyncCodeLensDataPoint?> CreateDataPointAsync(CodeLensDescriptor descriptor, CancellationToken token) =>
        CreateDataPointAsync(descriptor, CodeLensDescriptorContext.None, token);

    /// <summary>
    /// Begins to follow a declaration.
    /// </summary>
    /// <param name="descriptor">The declaration.</param>
    /// <param name="descriptorContext">Where the declaration is.</param>
    /// <param name="token">Stops the search.</param>
    Task<IAsyncCodeLensDataPoint?> CreateDataPointAsync(CodeLensDescriptor descriptor, CodeLensDescriptorContext descriptorContext, CancellationToken token) =>
        CreateDataPointAsync(descriptor, token);
}
