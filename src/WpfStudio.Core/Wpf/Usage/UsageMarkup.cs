using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Wpf.Usage;

/// <summary>Markup that shows a control which is no view of its own: a page with one of it, or whatever sample is written for it.</summary>
public static class UsageMarkup
{
    /// <summary>The prefix a sample writes the control's namespace with.</summary>
    public const string Prefix = "c";
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private const string Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>The sample a control starts with.</summary>
    public static string For(string typeName) => $"<{Prefix}:{typeName} />";

    /// <summary>
    /// The page a sample is shown on. The sample is one element or several, may use the prefixes x and <see cref="Prefix"/>,
    /// and may declare others itself.
    /// </summary>
    /// <exception cref="InvalidOperationException">The sample is not well-formed.</exception>
    public static string Page(string sample, string clrNamespace)
    {
        string text = sample.Trim();
        if (text.Length == 0) throw new InvalidOperationException("Write the markup that shows the control.");
        // A namespace name is an attribute's value here, so nothing in it may end that value.
        string control = new XText(clrNamespace).ToString().Replace("\"", "&quot;", StringComparison.Ordinal);
        string page = $"""
            <Grid xmlns="{Presentation}" xmlns:x="{Xaml}" xmlns:{Prefix}="clr-namespace:{control}">
              <Grid Margin="24" HorizontalAlignment="Center" VerticalAlignment="Center">
            {text}
              </Grid>
            </Grid>
            """;
        try
        {
            using var reader = XmlReader.Create(new StringReader(page), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read()) { }
        }
        catch (XmlException exception)
        {
            // The sample starts on the third line of the page.
            throw new InvalidOperationException($"The sample markup is not well-formed: {exception.Message.Split(" Line ")[0]} (line {Math.Max(1, exception.LineNumber - 2)})", exception);
        }
        return page;
    }

    /// <summary>The namespace and the name of "Shop.Controls.RatingControl".</summary>
    public static (string Namespace, string Name) Split(string fullName)
    {
        int dot = fullName.LastIndexOf('.');
        return dot < 0 ? ("", fullName) : (fullName[..dot], fullName[(dot + 1)..]);
    }
}
