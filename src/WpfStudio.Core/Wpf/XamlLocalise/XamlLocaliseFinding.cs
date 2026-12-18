using WpfStudio.Core.Resx;

namespace WpfStudio.Core.Wpf.XamlLocalise;

/// <summary>How a text sits in the markup, which decides how it is replaced by a resource.</summary>
public enum XamlLocaliseShape
{
    /// <summary>An attribute value, such as <c>Content="Save"</c>; it becomes <c>{x:Static}</c> in place.</summary>
    Attribute,
    /// <summary>The <c>Value</c> attribute of a <c>Setter</c> whose property is text a person reads.</summary>
    SetterValue,
    /// <summary>The text content of an element without child elements, such as <c>&lt;Button&gt;OK&lt;/Button&gt;</c>.</summary>
    ElementText,
    /// <summary>Plain text in a property element, such as <c>&lt;Button.Content&gt;Save&lt;/Button.Content&gt;</c>.</summary>
    PropertyElement,
    /// <summary>Text next to child elements, such as the "Hello " of <c>&lt;TextBlock&gt;Hello &lt;Bold&gt;you&lt;/Bold&gt;&lt;/TextBlock&gt;</c>.</summary>
    MixedText,
}

/// <summary>
/// One text in a XAML file that a person will read: where it is, what WPF shows, and how it would be replaced. A finding with a
/// <see cref="Note"/> is listed but not ticked by default; one with <see cref="Blocked"/> cannot be moved automatically at all.
/// </summary>
public sealed record XamlLocaliseFinding
{
    public required string Path { get; init; }
    /// <summary>Where the text starts in the file, in characters; the place "go to" opens.</summary>
    public required int Offset { get; init; }
    public required int Line { get; init; }
    public required int Column { get; init; }
    /// <summary>The element as written, with its prefix: <c>Button</c>, <c>Setter</c>, <c>ui:Card</c>.</summary>
    public required string Element { get; init; }
    /// <summary>The element's <c>x:Name</c> (or <c>Name</c>); empty when it has none.</summary>
    public string ElementName { get; init; } = "";
    /// <summary>The property that holds the text (<c>Content</c>, <c>AutomationProperties.Name</c>), or "text" when it is not known.</summary>
    public required string Property { get; init; }
    /// <summary>The text as WPF shows it: references decoded, and white space collapsed as XAML collapses element content.</summary>
    public required string Text { get; init; }
    public required XamlLocaliseShape Shape { get; init; }
    /// <summary>Why the text is listed but not ticked by default; null when it is suggested.</summary>
    public string? Note { get; init; }
    /// <summary>Why the text cannot be moved automatically; null when it can.</summary>
    public string? Blocked { get; init; }

    public bool CanMove => Blocked is null;
    public bool IsSuggested => Note is null && Blocked is null;
    /// <summary>Moving it turns element content into an attribute, so the markup changes shape and not only its value.</summary>
    public bool ChangesShape => Shape is XamlLocaliseShape.ElementText or XamlLocaliseShape.PropertyElement;

    // How the text is replaced, in the offsets of the text that was scanned.
    /// <summary>The attribute value to replace, or the content to remove (element text up to its end tag, or the property element).</summary>
    public TextSpan Replace { get; init; }
    /// <summary>What replaces <see cref="Replace"/> when the text becomes an attribute: <c>" /&gt;"</c> to close the tag, or nothing.</summary>
    public string ReplaceWith { get; init; } = "";
    /// <summary>Where the new attribute goes in the start tag; -1 when the value is replaced in place.</summary>
    public int InsertAt { get; init; } = -1;
    /// <summary>The attribute the text becomes (<c>Text</c>, <c>Content</c>, <c>Header</c>, <c>Value</c>); empty when it stays an attribute.</summary>
    public string AttributeName { get; init; } = "";
    /// <summary>What goes before the new attribute: a space, or a line break and the indentation of the tag's other attributes.</summary>
    public string Separator { get; init; } = " ";
}

/// <summary>What one XAML file holds: its findings, or why it was skipped. <see cref="Text"/> is the text that was read.</summary>
public sealed record XamlLocaliseFileScan(string Path, string Text, IReadOnlyList<XamlLocaliseFinding> Findings, string? Skipped = null);
