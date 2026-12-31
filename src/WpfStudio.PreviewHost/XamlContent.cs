using System.IO;
using System.Text;
using System.Xml;

namespace WpfStudio.PreviewHost;

/// <summary>
/// What a XAML text says, apart from how it is written: its elements, attributes and text in their order, without the line breaks and
/// indentation between them, the spaces inside a tag, and the comments. Two texts that say the same make the same view, so only the
/// positions of their elements and attributes differ.
/// </summary>
internal sealed class XamlContent
{
    /// <summary>Marks where a comment stood. XML does not allow the character, so no text contains it.</summary>
    private const char CommentMark = '\u0001';
    private readonly List<string> _tokens = [];
    private readonly List<string> _values = [];

    /// <summary>Where each element and attribute is, in document order, as an XML reader counts: from 1, and at the first character of the name.</summary>
    public List<(int Line, int Column)> Positions { get; } = [];

    /// <summary>The attribute values and the text, which is where a view names the files it uses.</summary>
    public IReadOnlyList<string> Values => _values;

    private XamlContent() { }

    /// <summary>Reads the text, or returns null when it is not well-formed.</summary>
    public static XamlContent? Read(string text)
    {
        var content = new XamlContent();
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), PreviewDocument.ReaderSettings);
            content.Read(reader);
            return content;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    public bool SaysTheSameAs(XamlContent other) =>
        Positions.Count == other.Positions.Count && _tokens.SequenceEqual(other._tokens, StringComparer.Ordinal);

    private void Read(XmlReader reader)
    {
        var lines = (IXmlLineInfo)reader;
        var text = new StringBuilder();
        // Inside x:XData the markup is data, in which a comment or a space can matter.
        int data = -1;
        bool Exact() => data >= 0 || reader.XmlSpace == XmlSpace.Preserve;
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    EndText(text);
                    if (data < 0 && reader.LocalName == "XData") data = reader.Depth;
                    int depth = reader.Depth;
                    bool isEmpty = reader.IsEmptyElement;
                    _tokens.Add("<" + reader.Name);
                    Positions.Add((lines.LineNumber, lines.LinePosition));
                    while (reader.MoveToNextAttribute())
                    {
                        _tokens.Add("@" + reader.Name);
                        _tokens.Add(reader.Value);
                        _values.Add(reader.Value);
                        Positions.Add((lines.LineNumber, lines.LinePosition));
                    }
                    if (isEmpty) _tokens.Add("/>");
                    if (isEmpty && data == depth) data = -1;
                    break;
                case XmlNodeType.EndElement:
                    EndText(text);
                    _tokens.Add(">");
                    if (data == reader.Depth) data = -1;
                    break;
                // Before the first element and after the last there is no content.
                case XmlNodeType.Whitespace when reader.Depth == 0:
                    break;
                case XmlNodeType.Text:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    if (Exact() && string.IsNullOrWhiteSpace(reader.Value)) AddExact(text, " " + reader.Value);
                    else text.Append(reader.Value);
                    break;
                case XmlNodeType.Comment:
                    if (Exact()) AddExact(text, "!" + reader.Value);
                    else text.Append(CommentMark);
                    break;
                case XmlNodeType.XmlDeclaration:
                    break;
                default:
                    AddExact(text, reader.NodeType + " " + reader.Name + " " + reader.Value);
                    break;
            }
        }
        EndText(text);
    }

    private void AddExact(StringBuilder text, string token)
    {
        EndText(text);
        _tokens.Add(token);
    }

    /// <summary>
    /// Between two elements only whether there is a space counts, because XAML makes one space of any run of them. In a text a comment
    /// counts too: it is kept where it stood, since taking it out could join two words.
    /// </summary>
    private void EndText(StringBuilder pending)
    {
        if (pending.Length == 0) return;
        string text = pending.ToString();
        pending.Clear();
        string withoutComments = text.Replace(CommentMark.ToString(), "");
        if (withoutComments.Length == 0) return;
        if (string.IsNullOrWhiteSpace(withoutComments))
        {
            _tokens.Add(" ");
            return;
        }
        _tokens.Add("\"" + text);
        _values.Add(withoutComments);
    }
}
