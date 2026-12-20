namespace WpfStudio.Core.Wpf.XamlPropertyGrid;

/// <summary>The editor a row gets. Each refuses what its type cannot read, except <see cref="Text"/>.</summary>
public enum XamlPropertyGridEditorKind { Text, Choice, Boolean, Number, Integer, Thickness, CornerRadius, Brush, Color, FontFamily }

/// <summary>
/// A property the element can take, as the type information knows it: <paramref name="TypeName"/> is the full CLR name (null when unknown),
/// <paramref name="EnumValues"/> the names of an enumeration's members.
/// </summary>
public sealed record XamlPropertyGridPropertyType(string Name, string? TypeName, IReadOnlyList<string>? EnumValues = null);

/// <summary>How a row edits its value: the kind, the values a dropdown offers, and a number's bounds.</summary>
public sealed record XamlPropertyGridEditorSpec(XamlPropertyGridEditorKind Kind, IReadOnlyList<string> Choices, bool AllowsAuto = false, int Minimum = int.MinValue, int Maximum = int.MaxValue)
{
    public static XamlPropertyGridEditorSpec TextBox { get; } = new(XamlPropertyGridEditorKind.Text, []);
}

/// <summary>
/// One row of the property editor. <see cref="Value"/> is the decoded attribute value, null when the property is not set by an attribute.
/// <see cref="ElementStart"/> is set when the property is written with element syntax (or as the element's content), which the editor shows but does not edit.
/// </summary>
public sealed record XamlPropertyGridRowInfo(string Name, string Group, XamlPropertyGridEditorSpec Editor, string? Value, int? ElementStart, string? TypeName)
{
    public bool IsSet => Value is not null || ElementStart is not null;
    public bool IsMarkup => XamlPropertyGridValues.IsMarkup(Value);
}

/// <summary>
/// Turns an element and the properties its type has into the editor's rows: which editor each gets, which group it is in, and the order.
/// Set properties come first, by name; then the groups Layout, Appearance, Text, Common and Other, each by name.
/// </summary>
public static class XamlPropertyGridCatalog
{
    public const string SetGroup = "Set";
    public static IReadOnlyList<string> Groups { get; } = ["Layout", "Appearance", "Text", "Common", "Other"];

    private static readonly HashSet<string> LayoutNames = new(StringComparer.Ordinal)
    {
        "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight", "Margin", "Padding", "HorizontalAlignment", "VerticalAlignment",
        "HorizontalContentAlignment", "VerticalContentAlignment", "Orientation", "FlowDirection", "Stretch", "StretchDirection", "ClipToBounds",
        "UseLayoutRounding", "SnapsToDevicePixels", "LayoutTransform", "RenderTransform", "RenderTransformOrigin", "Panel.ZIndex", "Dock", "LastChildFill",
        "ShowGridLines", "SizeToContent", "ResizeMode", "WindowStartupLocation", "WindowState", "Left", "Top",
    };

    private static readonly HashSet<string> AppearanceNames = new(StringComparer.Ordinal)
    {
        "Background", "Foreground", "BorderBrush", "BorderThickness", "CornerRadius", "Opacity", "OpacityMask", "Visibility", "Effect", "Fill", "Stroke",
        "StrokeThickness", "Style", "Template", "Cursor", "WindowStyle", "AllowsTransparency", "Icon", "Source",
    };

    private static readonly HashSet<string> CommonNames = new(StringComparer.Ordinal)
    {
        "Content", "Header", "Title", "ToolTip", "IsEnabled", "IsChecked", "IsReadOnly", "IsDefault", "IsCancel", "Command", "CommandParameter",
        "CommandTarget", "DataContext", "Tag", "Focusable", "IsTabStop", "TabIndex", "ItemsSource", "SelectedItem", "SelectedIndex", "SelectedValue",
        "SelectedValuePath", "DisplayMemberPath", "ItemTemplate", "ContentTemplate", "Value", "Minimum", "Maximum", "IsExpanded", "IsSelected",
        "IsHitTestVisible", "ContextMenu", "AutomationProperties.Name", "Name",
    };

    private static readonly HashSet<string> TextNames = new(StringComparer.Ordinal)
    {
        "Text", "TextWrapping", "TextAlignment", "TextTrimming", "TextDecorations", "LineHeight", "LineStackingStrategy", "CharacterSpacing",
        "AcceptsReturn", "AcceptsTab", "MaxLength", "MaxLines", "MinLines", "CaretBrush", "SelectionBrush", "PasswordChar", "Language",
    };

    /// <summary>Lengths that read "Auto" as "as large as the content needs" (which a number box must still let the user choose).</summary>
    private static readonly HashSet<string> AutoLengths = new(StringComparer.Ordinal) { "Width", "Height" };
    private static readonly HashSet<string> ContentNames = new(StringComparer.Ordinal) { "Content", "Child", "Children", "Items", "Inlines", "Text", "Blocks" };

    /// <summary>The group of a property: its name decides when it is a well-known one, else its type (a brush is appearance, a font is text).</summary>
    public static string GroupOf(string name, string? typeName)
    {
        name = name[(name.IndexOf(':') + 1)..]; // p:Grid.Row is grouped as Grid.Row.
        if (name.StartsWith("Grid.", StringComparison.Ordinal) || name.StartsWith("Canvas.", StringComparison.Ordinal) || name.StartsWith("DockPanel.", StringComparison.Ordinal)
            || LayoutNames.Contains(name)) return "Layout";
        if (name.StartsWith("Font", StringComparison.Ordinal) || TextNames.Contains(name)) return "Text";
        if (AppearanceNames.Contains(name)) return "Appearance";
        if (CommonNames.Contains(name)) return "Common";
        return typeName is "System.Windows.Media.Brush" or "System.Windows.Media.Color" ? "Appearance" : "Other";
    }

    /// <summary>The editor for a property of this type; anything not known gets the text box.</summary>
    public static XamlPropertyGridEditorSpec EditorFor(XamlPropertyGridPropertyType property)
    {
        var type = property.TypeName is { } name ? PropertyValueChoices.ValueTypeName(name) : null;
        if (property.EnumValues is { Count: > 0 } values) return new(XamlPropertyGridEditorKind.Choice, values);
        return type switch
        {
            "System.Boolean" => new(XamlPropertyGridEditorKind.Boolean, []),
            "System.Double" or "System.Single" or "System.Decimal" => new(XamlPropertyGridEditorKind.Number, [], AutoLengths.Contains(property.Name)),
            "System.Int32" => new(XamlPropertyGridEditorKind.Integer, []),
            "System.Int16" => new(XamlPropertyGridEditorKind.Integer, [], Minimum: short.MinValue, Maximum: short.MaxValue),
            "System.Byte" => new(XamlPropertyGridEditorKind.Integer, [], Minimum: 0, Maximum: byte.MaxValue),
            "System.Windows.Thickness" => new(XamlPropertyGridEditorKind.Thickness, []),
            "System.Windows.CornerRadius" => new(XamlPropertyGridEditorKind.CornerRadius, []),
            "System.Windows.Media.Brush" => new(XamlPropertyGridEditorKind.Brush, PropertyValueChoices.ColorNames),
            "System.Windows.Media.Color" => new(XamlPropertyGridEditorKind.Color, PropertyValueChoices.ColorNames),
            "System.Windows.Media.FontFamily" => new(XamlPropertyGridEditorKind.FontFamily, []),
            "System.Windows.FontWeight" or "System.Windows.FontStyle" or "System.Windows.FontStretch" => new(XamlPropertyGridEditorKind.Choice, PropertyValueChoices.For(type)),
            _ => XamlPropertyGridEditorSpec.TextBox,
        };
    }

    /// <summary>
    /// The layout properties the parent gives its children: a Grid's rows and columns (bounded by its definitions), a DockPanel's side, a Canvas's position.
    /// Named without a prefix; <see cref="XamlPropertyGridElement.Attached"/> spells them for an element.
    /// </summary>
    public static IReadOnlyList<(XamlPropertyGridPropertyType Property, XamlPropertyGridEditorSpec Editor)> AttachedFor(XamlPropertyGridParent? parent)
    {
        if (parent is null) return [];
        if (parent.IsPresentation("Grid"))
            return
            [
                (new("Grid.Row", "System.Int32"), new(XamlPropertyGridEditorKind.Integer, [], Minimum: 0, Maximum: parent.RowCount - 1)),
                (new("Grid.Column", "System.Int32"), new(XamlPropertyGridEditorKind.Integer, [], Minimum: 0, Maximum: parent.ColumnCount - 1)),
                (new("Grid.RowSpan", "System.Int32"), new(XamlPropertyGridEditorKind.Integer, [], Minimum: 1, Maximum: parent.RowCount)),
                (new("Grid.ColumnSpan", "System.Int32"), new(XamlPropertyGridEditorKind.Integer, [], Minimum: 1, Maximum: parent.ColumnCount)),
            ];
        if (parent.IsPresentation("DockPanel"))
            return [(new("DockPanel.Dock", "System.Windows.Controls.Dock"), new(XamlPropertyGridEditorKind.Choice, ["Left", "Top", "Right", "Bottom"]))];
        if (parent.IsPresentation("Canvas"))
            return [.. new[] { "Canvas.Left", "Canvas.Top", "Canvas.Right", "Canvas.Bottom" }.Select(name => (new XamlPropertyGridPropertyType(name, "System.Double"), new XamlPropertyGridEditorSpec(XamlPropertyGridEditorKind.Number, [])))];
        return [];
    }

    /// <summary>
    /// The rows for <paramref name="element"/>: every property of <paramref name="properties"/>, the parent's layout properties, and every attribute
    /// the element sets that neither lists (as text). Directives (x:Name, x:Key, x:Class) and namespace declarations are not rows.
    /// </summary>
    public static IReadOnlyList<XamlPropertyGridRowInfo> Rows(XamlPropertyGridElement element, IReadOnlyList<XamlPropertyGridPropertyType> properties)
    {
        var rows = new Dictionary<string, XamlPropertyGridRowInfo>(StringComparer.Ordinal);
        XamlPropertyGridRowInfo Row(string name, string? typeName, XamlPropertyGridEditorSpec editor)
        {
            var value = element.Attribute(name)?.Value;
            int? elementStart = value is not null ? null
                : element.PropertyElements.FirstOrDefault(property => property.Member == name)?.Start
                    ?? (element.HasContent && ContentNames.Contains(name) ? element.Start : null);
            return new(name, GroupOf(name, typeName), editor, value, elementStart, typeName);
        }
        foreach (var property in properties)
            // The name is shown in the title; renaming it is a refactoring, and Name beside x:Name would set it twice.
            if (!rows.ContainsKey(property.Name) && (property.Name != "Name" || element.Attribute("Name") is not null)) rows[property.Name] = Row(property.Name, property.TypeName, EditorFor(property));
        // A RowDefinition inside Grid.RowDefinitions is not laid out by the Grid; only its children are.
        // Spelled with the prefix the presentation namespace has here, so an existing p:Grid.Row fills the row and a new one is written the same way.
        foreach (var (property, editor) in AttachedFor(element.IsInPropertyElement ? null : element.Parent))
            if (element.Attached(property.Name) is { } spelled) rows[spelled] = Row(spelled, property.TypeName, editor);
        foreach (var attribute in element.Attributes)
            if (!rows.ContainsKey(attribute.Name) && !IsDirective(attribute.Name)) rows[attribute.Name] = Row(attribute.Name, null, XamlPropertyGridEditorSpec.TextBox);
        foreach (var property in element.PropertyElements)
            if (!rows.ContainsKey(property.Member)) rows[property.Member] = Row(property.Member, null, XamlPropertyGridEditorSpec.TextBox);
        return [.. rows.Values.OrderBy(row => row.IsSet ? 0 : 1 + Groups.IndexOf(row.Group)).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static bool IsDirective(string name) => name is "x:Name" or "x:Key" or "x:Class" or "x:ClassModifier" or "x:Uid" or "x:Shared" or "x:FieldModifier";

    private static int IndexOf(this IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++) if (list[i] == value) return i;
        return list.Count;
    }
}
