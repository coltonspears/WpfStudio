using Microsoft.VisualStudio.Imaging.Interop;

namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// How an item of a tree looks, with its pictures.
/// </summary>
public interface ITreeDisplayItemWithImages : ITreeDisplayItem
{
    ImageMoniker IconMoniker { get; }

    ImageMoniker ExpandedIconMoniker { get; }

    ImageMoniker OverlayIconMoniker { get; }

    ImageMoniker StateIconMoniker { get; }
}
