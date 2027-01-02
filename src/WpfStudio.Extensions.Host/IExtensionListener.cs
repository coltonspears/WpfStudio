using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// Is told of each extension that the host runs.
/// </summary>
internal interface IExtensionListener
{
    /// <summary>
    /// An extension was added. None of its code has run yet.
    /// </summary>
    /// <param name="extension">What it contains.</param>
    /// <param name="context">Loads its libraries.</param>
    void Add(ExtensionIndex extension, ExtensionLoadContext context);

    /// <summary>
    /// Extensions may run their code from now on.
    /// </summary>
    void Begin()
    {
    }

    /// <summary>
    /// The window closes.
    /// </summary>
    void Stop()
    {
    }
}
