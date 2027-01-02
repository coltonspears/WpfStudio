using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.CodeLens.Remoting;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Says "old" about everything, built with an SDK that doesn't tell yet where a declaration is.
/// </summary>
[Export(typeof(IAsyncCodeLensDataPointProvider))]
[Name("Old")]
[ContentType("code")]
internal sealed class OldLens : IAsyncCodeLensDataPointProvider
{
    /// <inheritdoc/>
    public Task<bool> CanCreateDataPointAsync(CodeLensDescriptor descriptor, CancellationToken token = default) => Task.FromResult(true);

    /// <inheritdoc/>
    public Task<IAsyncCodeLensDataPoint?> CreateDataPointAsync(CodeLensDescriptor descriptor, CancellationToken token = default) => Task.FromResult<IAsyncCodeLensDataPoint?>(new OldPoint(descriptor));

    private sealed class OldPoint(CodeLensDescriptor descriptor) : IAsyncCodeLensDataPoint
    {
        public event AsyncEventHandler? InvalidatedAsync
        {
            add { }
            remove { }
        }

        public CodeLensDescriptor Descriptor => descriptor;

        public Task<CodeLensDataPointDescriptor?> GetDataAsync(CancellationToken token = default) => Task.FromResult<CodeLensDataPointDescriptor?>(new CodeLensDataPointDescriptor
        {
            Description = "old"
        });

        public Task<CodeLensDetailsDescriptor?> GetDetailsAsync(CancellationToken token = default) => Task.FromResult<CodeLensDetailsDescriptor?>(null);
    }
}
