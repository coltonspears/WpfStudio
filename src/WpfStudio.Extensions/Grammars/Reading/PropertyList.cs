using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Extensions.Grammars.Reading;

/// <summary>
/// Reads the XML files that TextMate keeps grammars in.
/// </summary>
internal static class PropertyList
{
    /// <summary>
    /// Reads a file's text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The same content as JSON would have it. Null when it isn't such a file.</returns>
    public static JsonObject? Read(string text)
    {
        // The files name Apple's document type, which isn't needed and mustn't be fetched.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null
        };
        using var reader = XmlReader.Create(new StringReader(text), settings);

        return XDocument.Load(reader).Root?.Elements().FirstOrDefault() is { } root ? ReadValue(root) as JsonObject : null;
    }

    private static JsonNode? ReadValue(XElement element) => element.Name.LocalName switch
    {
        "dict"    => ReadObject(element),
        "array"   => new JsonArray([.. element.Elements().Select(ReadValue)]),
        "true"    => JsonValue.Create(true),
        "false"   => JsonValue.Create(false),
        "integer" => JsonValue.Create(long.Parse(element.Value, CultureInfo.InvariantCulture)),
        _         => JsonValue.Create(element.Value)
    };

    // A key and its value are beside each other.
    private static JsonObject ReadObject(XElement element)
    {
        var read = new JsonObject();
        foreach (var key in element.Elements("key"))
        {
            if (key.ElementsAfterSelf().FirstOrDefault() is { } value)
            {
                read[key.Value] = ReadValue(value);
            }
        }

        return read;
    }
}
