using System.Xml;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Xaml.TemplateCopy;

/// <summary>Whether the copy is the control's template alone or its whole default style, template setter included.</summary>
public enum TemplateCopyKind { Template, Style }

/// <summary>The names the copy commands carry as XAML refactoring kinds, so Ctrl+. can list them beside the worker's refactorings.</summary>
public static class TemplateCopyKinds
{
    public const string Template = "TemplateCopy.Template", Style = "TemplateCopy.Style";
    public const string TemplateTitle = "Edit a copy of the template…", StyleTitle = "Edit a copy of the style…";

    public static bool TryParse(string? kind, out TemplateCopyKind result)
    {
        result = kind == Style ? TemplateCopyKind.Style : TemplateCopyKind.Template;
        return kind is Template or Style;
    }
}

/// <summary>
/// The object element whose start tag holds the caret. <paramref name="Template"/> and <paramref name="Style"/> are the values of
/// those attributes when the element sets them; the <c>Has…Element</c> flags say it sets them in a property element instead.
/// </summary>
public sealed record TemplateCopyElement(int Start, int StartTagEnd, string QualifiedName, string Prefix, string LocalName, string NamespaceUri,
    bool IsRoot, string? Template, string? Style, bool HasTemplateElement, bool HasStyleElement)
{
    /// <summary>Whether the element is written in one of WPF's own XAML namespaces, so its type is one of the framework's.</summary>
    public bool IsFrameworkType => TemplateCopyTarget.IsPresentationNamespace(NamespaceUri);
}

/// <summary>Finds the element a template copy is for: the object element whose start tag holds the caret.</summary>
public static class TemplateCopyTarget
{
    public const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public const string Language = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>WPF's presentation namespace and the later names XAML 2009 gave it.</summary>
    public static bool IsPresentationNamespace(string? uri) => uri is Presentation
        or "http://schemas.microsoft.com/netfx/2007/xaml/presentation" or "http://schemas.microsoft.com/netfx/2009/xaml/presentation";

    /// <summary>
    /// The object element whose start tag contains <paramref name="offset"/>, or null when the caret is elsewhere, on a property
    /// element such as <c>&lt;Button.Template&gt;</c>, or the XAML is not well formed.
    /// </summary>
    public static TemplateCopyElement? Find(string text, int offset)
    {
        if (string.IsNullOrEmpty(text) || offset < 0 || offset > text.Length) return null;
        XamlPropertySourceDocument document;
        try
        {
            document = XamlPropertySourceDocument.Parse(text);
        }
        catch (XmlException)
        {
            return null;
        }
        // Start tags do not nest, so at most one holds the caret.
        var element = document.Elements.FirstOrDefault(candidate => offset >= candidate.Start && offset <= candidate.StartTagEnd);
        if (element is null || element.Xml.Name.LocalName.Contains('.', StringComparison.Ordinal)) return null;
        int colon = element.Name.IndexOf(':', StringComparison.Ordinal);
        string prefix = colon < 0 ? "" : element.Name[..colon];
        string local = element.Xml.Name.LocalName;
        bool PropertyElement(string property) => element.Children.Any(child => child.Xml.Name.LocalName.EndsWith("." + property, StringComparison.Ordinal)
            && child.Xml.Name.LocalName.IndexOf('.', StringComparison.Ordinal) == child.Xml.Name.LocalName.Length - property.Length - 1);
        string? Attribute(string name) => element.Xml.Attribute(name)?.Value;
        return new(element.Start, element.StartTagEnd, element.Name, prefix, local, element.Xml.Name.NamespaceName, element.Parent is null,
            Attribute("Template"), Attribute("Style"), PropertyElement("Template"), PropertyElement("Style"));
    }
}
