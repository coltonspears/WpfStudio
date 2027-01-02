using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Goes through window frames.
/// </summary>
/// <param name="frames">The frames.</param>
internal sealed class WindowFrameEnumerator(IReadOnlyList<IVsWindowFrame> frames) : ListEnumerator<IVsWindowFrame>(frames), IEnumWindowFrames
{
    private readonly IReadOnlyList<IVsWindowFrame> _frames = frames;

    /// <inheritdoc/>
    public int Clone(out IEnumWindowFrames ppenum)
    {
        ppenum = new WindowFrameEnumerator(_frames) { Position = Position };

        return VSConstants.S_OK;
    }
}
