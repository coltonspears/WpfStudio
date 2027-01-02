namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// Opens web pages.
/// </summary>
public interface IIdeBrowser
{
    /// <summary>
    /// Opens a page in the user's browser. Only http and https addresses are opened.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>False when the address isn't a web page.</returns>
    bool Open(string address);
}
