using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.Composition;

/// <summary>
/// The parts that extensions export, such as the taggers and margins of an editor.
/// </summary>
internal interface IExtensionParts
{
    /// <summary>
    /// Adds the parts of an extension. Its libraries are loaded only once somebody asks for a part.
    /// </summary>
    /// <param name="extension">What the extension contains.</param>
    /// <param name="context">Loads its libraries.</param>
    void Add(ExtensionIndex extension, ExtensionLoadContext context);

    /// <summary>
    /// Lets editors have the parts that have been added so far. Parts that are added later reach them at once, unless others are in use.
    /// </summary>
    void Begin();
}
