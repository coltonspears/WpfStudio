namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Opens pages in a browser.
/// </summary>
public interface IVsWebBrowsingService
{
    int Navigate(string lpszURL, uint dwNaviageFlags, out IVsWindowFrame ppFrame);
}
