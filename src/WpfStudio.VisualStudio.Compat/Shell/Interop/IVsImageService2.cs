namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Supplies the pictures of the image catalogue.
/// </summary>
public interface IVsImageService2
{
    IVsUIObject GetImage(Imaging.Interop.ImageMoniker moniker, Imaging.Interop.ImageAttributes attributes);

    Imaging.Interop.ImageMoniker GetImageMonikerForFile(string filename);
}
