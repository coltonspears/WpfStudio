using System.Xml.Linq;

namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Reads XML by local name and answers with empty text for what isn't there.
/// </summary>
internal static class ManifestXmlEx
{
    /// <summary>
    /// The first child with this name.
    /// </summary>
    public static XElement? Child(this XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(element => element.Name.LocalName == name);

    /// <summary>
    /// The children with this name.
    /// </summary>
    public static IEnumerable<XElement> Children(this XElement? parent, string name) =>
        parent?.Elements().Where(element => element.Name.LocalName == name) ?? [];

    /// <summary>
    /// The text of the first child with this name.
    /// </summary>
    public static string Text(this XElement? parent, string name) => parent.Child(name)?.Value.Trim() ?? "";

    /// <summary>
    /// The value of the attribute with this name.
    /// </summary>
    public static string Value(this XElement element, string name) =>
        element.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == name)?.Value.Trim() ?? "";
}
