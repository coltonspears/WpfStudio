namespace WpfStudio.Core.Wpf.XamlAbbreviation;

/// <summary>Why an abbreviation could not be read. <see cref="Position"/> counts from 1, as a person counts the characters they typed.</summary>
public sealed record XamlAbbreviationError(string Message, int Position)
{
    /// <summary>The message with the abbreviation it is about, for the status bar: "Expected an element name at 6 in `Grid&gt;&gt;Button`".</summary>
    public string Describe(string abbreviation) => $"{Message} in `{abbreviation}`";
}

/// <summary>What one decorator of an element says, in the order it was written.</summary>
public enum XamlAbbreviationPartKind
{
    /// <summary><c>#name</c>: <c>x:Name</c>.</summary>
    Name,
    /// <summary><c>.Key</c>: <c>Style="{StaticResource Key}"</c>.</summary>
    Style,
    /// <summary><c>[Name=value]</c>, written as typed.</summary>
    Attribute,
    /// <summary><c>[Name=@Path]</c>: <c>{Binding Path}</c>.</summary>
    Binding,
    /// <summary><c>[Name]</c>: an empty value to fill in.</summary>
    EmptyAttribute,
    /// <summary><c>@r1</c>, <c>@c2</c>, <c>@rs2</c>, <c>@cs3</c>, <c>@dTop</c>: an attached property of the parent panel.</summary>
    Attached,
}

/// <summary>One attribute an element will be written with. <see cref="Value"/> may still hold <c>$</c> numbering.</summary>
public sealed record XamlAbbreviationPart(XamlAbbreviationPartKind Kind, string Name, string Value, int Position);

/// <summary>An element or a group of an abbreviation, with how many times it is written.</summary>
public abstract class XamlAbbreviationNode(int position)
{
    /// <summary>Where it starts in the abbreviation, counting from 1.</summary>
    public int Position { get; } = position;
    /// <summary>How many times it is written (<c>*n</c>); 1 when it is not repeated.</summary>
    public int Repeat { get; internal set; } = 1;
    public IReadOnlyList<XamlAbbreviationNode> Children => ChildList;
    internal List<XamlAbbreviationNode> ChildList { get; } = [];
}

/// <summary><c>(A&gt;B)+C</c>: what is between the parentheses, which can be repeated as a whole.</summary>
public sealed class XamlAbbreviationGroupNode(int position) : XamlAbbreviationNode(position);

/// <summary>One element: its type name, its attributes and its text.</summary>
public sealed class XamlAbbreviationElementNode(int position, string writtenName, string typeName) : XamlAbbreviationNode(position)
{
    /// <summary>What was typed, such as <c>btn</c>.</summary>
    public string WrittenName { get; } = writtenName;
    /// <summary>The element written, such as <c>Button</c>: the short name's type, or the name as typed.</summary>
    public string TypeName { get; } = typeName;
    public IReadOnlyList<XamlAbbreviationPart> Parts => PartList;
    internal List<XamlAbbreviationPart> PartList { get; } = [];
    /// <summary>What <c>{text}</c> gave, or null; may still hold <c>$</c> numbering.</summary>
    public string? Text { get; internal set; }
    /// <summary>The heights of <c>Grid[rows=…]</c>, or null.</summary>
    public IReadOnlyList<string>? Rows { get; internal set; }
    /// <summary>The widths of <c>Grid[cols=…]</c>, or null.</summary>
    public IReadOnlyList<string>? Columns { get; internal set; }
}

/// <summary>The short names and which property an element's <c>{text}</c> sets.</summary>
public static class XamlAbbreviationNames
{
    /// <summary>Short names, matched exactly and case-sensitively, so that a real type name always wins.</summary>
    public static IReadOnlyDictionary<string, string> ShortNames { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["g"] = "Grid", ["sp"] = "StackPanel", ["sph"] = "StackPanel", ["dp"] = "DockPanel", ["wp"] = "WrapPanel", ["bd"] = "Border",
        ["sv"] = "ScrollViewer", ["vb"] = "Viewbox", ["btn"] = "Button", ["tb"] = "TextBlock", ["tbx"] = "TextBox", ["lbl"] = "Label",
        ["cb"] = "ComboBox", ["chk"] = "CheckBox", ["rb"] = "RadioButton", ["lb"] = "ListBox", ["lv"] = "ListView", ["dg"] = "DataGrid",
        ["ic"] = "ItemsControl", ["tc"] = "TabControl", ["ti"] = "TabItem", ["gb"] = "GroupBox", ["exp"] = "Expander", ["img"] = "Image",
        ["sep"] = "Separator", ["rect"] = "Rectangle", ["el"] = "Ellipse", ["pb"] = "ProgressBar", ["sl"] = "Slider", ["mi"] = "MenuItem",
        ["uc"] = "UserControl",
    };

    /// <summary>Attributes a short name writes by itself; one written in the abbreviation replaces it.</summary>
    internal static IReadOnlyList<(string Name, string Value)> ImpliedAttributes(string writtenName) =>
        writtenName == "sph" ? [("Orientation", "Horizontal")] : [];

    private static readonly HashSet<string> TextOwners = new(StringComparer.Ordinal) { "TextBlock", "TextBox", "Run", "AccessText" };

    private static readonly HashSet<string> HeaderOwners = new(StringComparer.Ordinal)
    {
        "TabItem", "GroupBox", "Expander", "MenuItem", "TreeViewItem", "HeaderedContentControl", "HeaderedItemsControl",
        "DataGridTextColumn", "DataGridCheckBoxColumn", "DataGridTemplateColumn", "DataGridComboBoxColumn", "GridViewColumn",
    };

    private static readonly HashSet<string> ContentOwners = new(StringComparer.Ordinal)
    {
        "Button", "ToggleButton", "RepeatButton", "Label", "CheckBox", "RadioButton", "ContentControl", "ContentPresenter",
        "ListBoxItem", "ComboBoxItem", "ListViewItem", "ScrollViewer", "Window", "UserControl", "Page", "ToolTip", "Frame", "StatusBarItem",
    };

    /// <summary>The property <c>{text}</c> sets on <paramref name="typeName"/>, or null when the text goes between the tags.</summary>
    public static string? ContentProperty(string typeName) =>
        TextOwners.Contains(typeName) ? "Text" : HeaderOwners.Contains(typeName) ? "Header" : ContentOwners.Contains(typeName) ? "Content" : null;
}
