using System.Windows.Media;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Gives extensions WpfStudio's pictures for the names of the image catalogue.
/// </summary>
internal sealed class ImageService : IVsImageService2
{
    /// <inheritdoc/>
    public IVsUIObject? GetImage(ImageMoniker moniker, ImageAttributes attributes) => OwnImages.ImageOf(moniker) is { } image ? new Picture(image) : null;

    /// <inheritdoc/>
    public ImageMoniker GetImageMonikerForFile(string filename) => OwnImages.OfFile(filename ?? "");

    // The picture is always one of WPF, whatever form was asked for, so there is no form to tell.
    private sealed class Picture(ImageSource image) : IVsUIObject
    {
        /// <inheritdoc/>
        public int get_Type(out string? pTypeName)
        {
            pTypeName = null;

            return VSConstants.E_NOTIMPL;
        }

        /// <inheritdoc/>
        public int get_Format(out uint pdwDataFormat)
        {
            pdwDataFormat = 0;

            return VSConstants.E_NOTIMPL;
        }

        /// <inheritdoc/>
        public int get_Data(out object pVar)
        {
            pVar = image;

            return VSConstants.S_OK;
        }

        /// <inheritdoc/>
        public int Equals(IVsUIObject pOtherObject, out bool pfAreEqual)
        {
            pfAreEqual = ReferenceEquals(this, pOtherObject);

            return VSConstants.S_OK;
        }
    }
}
