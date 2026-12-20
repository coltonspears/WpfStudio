using System.Text;

namespace WpfStudio.Core.Wpf.XamlToolbox;

/// <summary>The groups of the Insert control palette, in the order the palette shows them.</summary>
public enum XamlToolboxCategory { Layout, Input, Data, TextAndMedia, Menus, Shapes, ThisProject, Patterns }

/// <summary>
/// A control or pattern the palette inserts. <see cref="Body"/> is a snippet in the <see cref="Text.CodeSnippet"/> syntax
/// (<c>$name=default$</c> fields, <c>$end$</c> for the caret) whose <c>%token%</c>s are binding names, filled by
/// <see cref="XamlToolboxCatalog.Render"/> from the view model when it is known and with placeholders when it is not.
/// </summary>
public sealed record XamlToolboxControl(string Id, string Title, XamlToolboxCategory Category, string Description, string Body, string Keywords = "")
{
    /// <summary>The CLR namespace a control of the user's project lives in; the file needs an <c>xmlns</c> prefix for it.</summary>
    public string? ClrNamespace { get; init; }
    /// <summary>The type name without namespace, for a control of the user's project.</summary>
    public string? TypeName { get; init; }
    public string CategoryLabel => XamlToolboxCatalog.Label(Category);
}

/// <summary>
/// The names bindings in inserted XAML use. Each is null when the view model does not have a suitable member, and the
/// inserted XAML then carries a placeholder the user types over.
/// </summary>
public sealed record XamlToolboxBindings(string? Collection = null, string? Text = null, string? Command = null, string? Flag = null,
    string? Busy = null, string? Number = null, string? Date = null, string? Selected = null)
{
    /// <summary>The members of one item of <see cref="Collection"/>, by name, with their type as the language worker spells it.</summary>
    public IReadOnlyList<XamlToolboxMember> ItemMembers { get; init; } = [];
    /// <summary>The view model's type name, for the palette's note; null when the DataContext type is unknown.</summary>
    public string? ViewModel { get; init; }
    public static XamlToolboxBindings None { get; } = new();
}

/// <summary>A bindable property and its type as written in C#, such as <c>ObservableCollection&lt;Customer&gt;</c>.</summary>
public sealed record XamlToolboxMember(string Name, string Type);

/// <summary>The built-in entries of the Insert control palette and how an entry becomes snippet text.</summary>
public static class XamlToolboxCatalog
{
    private static IReadOnlyList<XamlToolboxControl>? _all;

    /// <summary>Every built-in entry. Created on first use: nothing here is needed until the palette opens.</summary>
    public static IReadOnlyList<XamlToolboxControl> All => _all ??= Create();

    public static string Label(XamlToolboxCategory category) => category switch
    {
        XamlToolboxCategory.TextAndMedia => "Text and media",
        XamlToolboxCategory.ThisProject => "This project",
        _ => category.ToString()
    };

    /// <summary>The element names that hold a single child or a single piece of content.</summary>
    public static bool TakesOneChild(string elementName)
    {
        var local = elementName[(elementName.IndexOf(':') + 1)..];
        var dot = local.IndexOf('.');
        if (dot >= 0) return SingleValueProperties.Contains(local[(dot + 1)..]);
        return SingleChildElements.Contains(local);
    }

    private static readonly HashSet<string> SingleChildElements = new(StringComparer.Ordinal)
    {
        "Border", "Window", "UserControl", "Page", "ContentControl", "Button", "ToggleButton", "CheckBox", "RadioButton", "RepeatButton",
        "ScrollViewer", "Viewbox", "GroupBox", "Expander", "Label", "TabItem", "ListBoxItem", "ComboBoxItem", "ListViewItem", "ToolTip",
        "Decorator", "AdornerDecorator", "HeaderedContentControl", "StatusBarItem", "Popup", "DataTemplate", "ControlTemplate",
        "ItemsPanelTemplate", "HierarchicalDataTemplate", "Frame", "NavigationWindow"
    };

    private static readonly HashSet<string> SingleValueProperties = new(StringComparer.Ordinal)
    {
        "Content", "Child", "Header", "ItemTemplate", "ContentTemplate", "Template", "ItemsPanel", "ToolTip", "ContextMenu", "Style", "DataContext"
    };

    /// <summary>
    /// The snippet text for <paramref name="control"/>: binding tokens replaced by <paramref name="bindings"/> or placeholders,
    /// <c>%parent%</c> by the element the caret is in and <c>%prefix%</c> by the xmlns prefix of a project control.
    /// </summary>
    public static string Render(XamlToolboxControl control, XamlToolboxBindings bindings, string? parent = null, string? prefix = null)
    {
        var itemText = bindings.ItemMembers.FirstOrDefault(m => IsString(m.Type))?.Name ?? "Name";
        var children = bindings.ItemMembers.FirstOrDefault(m => IsCollection(m.Type))?.Name ?? "Children";
        var text = bindings.Text ?? "Name";
        var body = new StringBuilder(control.Body)
            .Replace("%datagridcolumns%", Columns(bindings, "        ", member => IsBool(member.Type)
                ? $"<DataGridCheckBoxColumn Header=\"{Header(member.Name)}\" Binding=\"{{Binding {member.Name}}}\" />"
                : $"<DataGridTextColumn Header=\"{Header(member.Name)}\" Binding=\"{{Binding {member.Name}}}\" />"))
            .Replace("%gridcolumns%", Columns(bindings, "            ", member => $"<GridViewColumn Header=\"{Header(member.Name)}\" DisplayMemberBinding=\"{{Binding {member.Name}}}\" />"))
            .Replace("%items%", bindings.Collection ?? "Items")
            .Replace("%itemText%", itemText)
            .Replace("%children%", children)
            .Replace("%textLabel%", Header(text) + ":")
            .Replace("%text%", text)
            .Replace("%command%", bindings.Command ?? "SaveCommand")
            .Replace("%bool%", bindings.Flag ?? "IsEnabled")
            .Replace("%busy%", bindings.Busy ?? "IsBusy")
            .Replace("%number%", bindings.Number ?? "Value")
            .Replace("%date%", bindings.Date ?? "Date")
            .Replace("%selected%", bindings.Selected ?? "SelectedItem")
            .Replace("%parent%", parent ?? "Grid")
            .Replace("%prefix%", prefix ?? "local");
        return body.ToString();
    }

    /// <summary>The XAML <paramref name="snippet"/> inserts when every field keeps its default, as shown in the palette's preview.</summary>
    public static string Preview(string snippet)
    {
        var builder = new StringBuilder();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in Text.SnippetCatalog.Parse(snippet))
        {
            switch (part)
            {
                case Text.SnippetLiteral literal:
                    builder.Append(literal.Text);
                    break;
                case Text.SnippetField field:
                    values[field.Name] = field.Default;
                    builder.Append(field.Default);
                    break;
                case Text.SnippetMirror mirror:
                    builder.Append(values.GetValueOrDefault(mirror.Name, mirror.Name));
                    break;
            }
        }
        // A caret marker on a line of its own leaves only its indentation; the preview drops that line.
        var lines = builder.ToString().Split('\n');
        return string.Join('\n', lines.Where((line, index) => line.Length == 0 || line.Trim().Length > 0 || index == 0)).TrimEnd();
    }

    /// <summary>
    /// Learns the binding names from the view model's properties: the first collection (by name, as the worker lists them),
    /// a text, a command, a flag, a busy flag, a number, a date and a "Selected…" property.
    /// </summary>
    public static XamlToolboxBindings Bindings(string? viewModel, IReadOnlyList<XamlToolboxMember> members, IReadOnlyList<XamlToolboxMember>? itemMembers = null)
    {
        if (members.Count == 0) return XamlToolboxBindings.None;
        string? First(Func<XamlToolboxMember, bool> test) => members.FirstOrDefault(test)?.Name;
        return new XamlToolboxBindings(
            Collection: First(m => IsCollection(m.Type)),
            Text: First(m => IsString(m.Type)),
            Command: First(m => m.Type.EndsWith("Command", StringComparison.Ordinal) || m.Type.Contains("Command<", StringComparison.Ordinal)),
            Flag: First(m => IsBool(m.Type) && !IsBusyName(m.Name)),
            Busy: First(m => IsBool(m.Type) && IsBusyName(m.Name)),
            Number: First(m => m.Type is "int" or "double" or "decimal" or "float" or "long" or "int?" or "double?"),
            Date: First(m => m.Type is "DateTime" or "DateTime?" or "DateOnly" or "DateTimeOffset" or "DateTimeOffset?"),
            Selected: First(m => m.Name.StartsWith("Selected", StringComparison.Ordinal) && !IsCollection(m.Type)))
        {
            ItemMembers = itemMembers ?? [],
            ViewModel = viewModel
        };
    }

    /// <summary>A sequence type a list control can show, excluding <c>string</c>, which is a sequence of characters.</summary>
    public static bool IsCollection(string type) => !IsString(type) && (type.EndsWith("[]", StringComparison.Ordinal)
        || type.Contains("Collection", StringComparison.Ordinal) || type.Contains("List", StringComparison.Ordinal)
        || type.Contains("IEnumerable", StringComparison.Ordinal) || type.Contains("ICollectionView", StringComparison.Ordinal));

    private static bool IsBusyName(string name) => name.Contains("Busy", StringComparison.Ordinal) || name.Contains("Loading", StringComparison.Ordinal) || name.Contains("Working", StringComparison.Ordinal);
    private static bool IsString(string type) => type is "string" or "string?" or "String";
    private static bool IsBool(string type) => type is "bool" or "bool?" or "Boolean";

    /// <summary>"CustomerName" becomes "Customer name", for a column header or a label.</summary>
    public static string Header(string name)
    {
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (i > 0 && char.IsUpper(c) && (char.IsLower(name[i - 1]) || i + 1 < name.Length && char.IsLower(name[i + 1]))) builder.Append(' ').Append(char.ToLowerInvariant(c));
            else builder.Append(c == '_' ? ' ' : c);
        }
        return builder.ToString().Trim();
    }

    /// <summary>One column per item property (at most eight), or two placeholder columns when the item type is unknown.</summary>
    private static string Columns(XamlToolboxBindings bindings, string indentation, Func<XamlToolboxMember, string> column)
    {
        var members = bindings.ItemMembers.Where(m => !IsCollection(m.Type)).Take(8).ToArray();
        if (members.Length == 0) members = [new("Name", "string"), new("Value", "string")];
        return string.Join("\n", members.Select(member => indentation + column(member)));
    }

    /// <summary>An entry for a control of the user's own project, written with the prefix the file maps its namespace to.</summary>
    public static XamlToolboxControl ProjectControl(string clrNamespace, string typeName, string kind) =>
        new("project:" + clrNamespace + "." + typeName, typeName, XamlToolboxCategory.ThisProject, $"{kind} in {clrNamespace}", "<%prefix%:" + typeName + " />$end$", kind)
        { ClrNamespace = clrNamespace, TypeName = typeName };

    private static XamlToolboxControl[] Create() =>
    [
        // Layout
        new("Grid", "Grid", XamlToolboxCategory.Layout, "Rows and columns",
            "<Grid>\n    <Grid.RowDefinitions>\n        <RowDefinition Height=\"$row=Auto$\" />\n        <RowDefinition Height=\"*\" />\n    </Grid.RowDefinitions>\n    <Grid.ColumnDefinitions>\n        <ColumnDefinition Width=\"*\" />\n        <ColumnDefinition Width=\"*\" />\n    </Grid.ColumnDefinitions>\n    $end$\n</Grid>", "rows columns table"),
        new("StackPanel", "StackPanel", XamlToolboxCategory.Layout, "Children one after another",
            "<StackPanel Orientation=\"$orientation=Vertical$\">\n    $end$\n</StackPanel>", "stack vertical horizontal"),
        new("DockPanel", "DockPanel", XamlToolboxCategory.Layout, "Children docked to the edges; the last fills the rest",
            "<DockPanel LastChildFill=\"True\">\n    <Border DockPanel.Dock=\"$dock=Top$\" Height=\"40\" />\n    $end$\n</DockPanel>", "dock edges"),
        new("WrapPanel", "WrapPanel", XamlToolboxCategory.Layout, "Children in a row that wraps",
            "<WrapPanel Orientation=\"$orientation=Horizontal$\">\n    $end$\n</WrapPanel>", "wrap flow"),
        new("UniformGrid", "UniformGrid", XamlToolboxCategory.Layout, "Cells of equal size",
            "<UniformGrid Rows=\"$rows=2$\" Columns=\"$columns=2$\">\n    $end$\n</UniformGrid>", "uniform cells tiles"),
        new("Canvas", "Canvas", XamlToolboxCategory.Layout, "Children at absolute positions",
            "<Canvas Width=\"$width=200$\" Height=\"$height=100$\">\n    <Rectangle Canvas.Left=\"10\" Canvas.Top=\"10\" Width=\"40\" Height=\"40\" Fill=\"SteelBlue\" />$end$\n</Canvas>", "absolute position"),
        new("Border", "Border", XamlToolboxCategory.Layout, "A frame, background and padding around one child",
            "<Border BorderBrush=\"$brush=Gray$\" BorderThickness=\"1\" CornerRadius=\"4\" Padding=\"8\">\n    $end$\n</Border>", "frame outline rounded"),
        new("ScrollViewer", "ScrollViewer", XamlToolboxCategory.Layout, "Scrolls one child that is larger than its space",
            "<ScrollViewer VerticalScrollBarVisibility=\"$vertical=Auto$\" HorizontalScrollBarVisibility=\"Disabled\">\n    $end$\n</ScrollViewer>", "scroll"),
        new("Viewbox", "Viewbox", XamlToolboxCategory.Layout, "Scales one child to fit",
            "<Viewbox Stretch=\"$stretch=Uniform$\">\n    $end$\n</Viewbox>", "scale zoom"),
        new("GroupBox", "GroupBox", XamlToolboxCategory.Layout, "A titled frame",
            "<GroupBox Header=\"$header=Details$\" Padding=\"8\">\n    $end$\n</GroupBox>", "group frame header"),
        new("Expander", "Expander", XamlToolboxCategory.Layout, "Content that folds away under a header",
            "<Expander Header=\"$header=More options$\" IsExpanded=\"False\">\n    $end$\n</Expander>", "collapse fold"),
        new("TabControl", "TabControl with tabs", XamlToolboxCategory.Layout, "Two TabItems to start from",
            "<TabControl>\n    <TabItem Header=\"$first=General$\">\n        $end$\n    </TabItem>\n    <TabItem Header=\"$second=Advanced$\">\n    </TabItem>\n</TabControl>", "tabs tabitem pages"),
        // Input
        new("Button", "Button", XamlToolboxCategory.Input, "Runs a command",
            "<Button Content=\"$text=Save$\" Command=\"{Binding $command=%command%$}\" />$end$", "click command"),
        new("ToggleButton", "ToggleButton", XamlToolboxCategory.Input, "A button that stays pressed",
            "<ToggleButton Content=\"$text=Bold$\" IsChecked=\"{Binding $path=%bool%$}\" />$end$", "toggle switch"),
        new("CheckBox", "CheckBox", XamlToolboxCategory.Input, "A yes/no choice",
            "<CheckBox Content=\"$text=Remember me$\" IsChecked=\"{Binding $path=%bool%$}\" />$end$", "check bool"),
        new("RadioButton", "RadioButton", XamlToolboxCategory.Input, "One choice of a group",
            "<RadioButton GroupName=\"$group=Choice$\" Content=\"$text=Option$\" />$end$", "radio option"),
        new("TextBox", "TextBox", XamlToolboxCategory.Input, "Text the user types, updated as it is typed",
            "<TextBox Text=\"{Binding $path=%text%$, UpdateSourceTrigger=PropertyChanged}\" />$end$", "input edit text"),
        new("PasswordBox", "PasswordBox", XamlToolboxCategory.Input, "Masked text. Its password does not bind: read it in code-behind",
            "<PasswordBox x:Name=\"$name=PasswordBox$\" />$end$", "password secret"),
        new("ComboBox", "ComboBox", XamlToolboxCategory.Input, "A drop-down list of choices",
            "<ComboBox ItemsSource=\"{Binding $items=%items%$}\" SelectedItem=\"{Binding $current=%selected%$}\" DisplayMemberPath=\"$display=%itemText%$\" />$end$", "dropdown select choice"),
        new("Slider", "Slider", XamlToolboxCategory.Input, "A number picked on a track",
            "<Slider Minimum=\"$min=0$\" Maximum=\"$max=100$\" Value=\"{Binding $path=%number%$}\" />$end$", "range number"),
        new("DatePicker", "DatePicker", XamlToolboxCategory.Input, "A date typed or picked from a calendar",
            "<DatePicker SelectedDate=\"{Binding $path=%date%$}\" />$end$", "date calendar"),
        new("RepeatButton", "RepeatButton", XamlToolboxCategory.Input, "Repeats its command while held down",
            "<RepeatButton Content=\"$text=+$\" Delay=\"400\" Interval=\"100\" Command=\"{Binding $command=%command%$}\" />$end$", "repeat spin"),
        // Data
        new("ListBox", "ListBox", XamlToolboxCategory.Data, "A list with a selection",
            "<ListBox ItemsSource=\"{Binding $items=%items%$}\" SelectedItem=\"{Binding $current=%selected%$}\" DisplayMemberPath=\"$display=%itemText%$\" />$end$", "list items"),
        new("ListView", "ListView with GridView", XamlToolboxCategory.Data, "Columns of item properties",
            "<ListView ItemsSource=\"{Binding $items=%items%$}\">\n    <ListView.View>\n        <GridView>\n%gridcolumns%\n        </GridView>\n    </ListView.View>\n</ListView>$end$", "list columns gridview table"),
        new("DataGrid", "DataGrid with columns", XamlToolboxCategory.Data, "An editable table; a column per item property",
            "<DataGrid ItemsSource=\"{Binding $items=%items%$}\" AutoGenerateColumns=\"False\" IsReadOnly=\"$readonly=True$\">\n    <DataGrid.Columns>\n%datagridcolumns%\n    </DataGrid.Columns>\n</DataGrid>$end$", "table grid columns rows"),
        new("TreeView", "TreeView with a template", XamlToolboxCategory.Data, "A tree with a HierarchicalDataTemplate",
            "<TreeView ItemsSource=\"{Binding $items=%items%$}\">\n    <TreeView.ItemTemplate>\n        <HierarchicalDataTemplate ItemsSource=\"{Binding $children=%children%$}\">\n            <TextBlock Text=\"{Binding $text=%itemText%$}\" />\n        </HierarchicalDataTemplate>\n    </TreeView.ItemTemplate>\n</TreeView>$end$", "tree hierarchy nodes"),
        new("ItemsControl", "ItemsControl with an ItemTemplate", XamlToolboxCategory.Data, "Items drawn by a DataTemplate, without selection",
            "<ItemsControl ItemsSource=\"{Binding $items=%items%$}\">\n    <ItemsControl.ItemTemplate>\n        <DataTemplate>\n            <TextBlock Text=\"{Binding $text=%itemText%$}\" />\n        </DataTemplate>\n    </ItemsControl.ItemTemplate>\n</ItemsControl>$end$", "repeater template items"),
        // Text and media
        new("TextBlock", "TextBlock", XamlToolboxCategory.TextAndMedia, "Read-only text",
            "<TextBlock Text=\"$text=Title$\" TextWrapping=\"Wrap\" />$end$", "text label"),
        new("Label", "Label", XamlToolboxCategory.TextAndMedia, "Text with an access key that focuses its target",
            "<Label Content=\"$text=_Name$\" Target=\"{Binding ElementName=$target=NameBox$}\" />$end$", "label caption"),
        new("Image", "Image", XamlToolboxCategory.TextAndMedia, "A picture from the project",
            "<Image Source=\"$source=/Assets/logo.png$\" Stretch=\"Uniform\" Width=\"$width=64$\" />$end$", "picture png icon"),
        new("MediaElement", "MediaElement", XamlToolboxCategory.TextAndMedia, "Plays audio or video",
            "<MediaElement Source=\"$source=media.mp4$\" LoadedBehavior=\"Manual\" />$end$", "video audio"),
        new("ProgressBar", "ProgressBar", XamlToolboxCategory.TextAndMedia, "Shows how far work has got",
            "<ProgressBar Minimum=\"0\" Maximum=\"$max=100$\" Value=\"{Binding $path=%number%$}\" Height=\"8\" />$end$", "progress busy"),
        new("Separator", "Separator", XamlToolboxCategory.TextAndMedia, "A thin line between items",
            "<Separator Margin=\"$margin=0,8$\" />$end$", "line divider"),
        // Menus
        new("Menu", "Menu", XamlToolboxCategory.Menus, "A menu bar with a File menu",
            "<Menu>\n    <MenuItem Header=\"_$menu=File$\">\n        <MenuItem Header=\"_$item=Open…$\" Command=\"{Binding $command=%command%$}\" />\n        <Separator />\n        <MenuItem Header=\"E_xit\" />\n    </MenuItem>\n</Menu>$end$", "menubar menuitem"),
        new("ContextMenu", "ContextMenu", XamlToolboxCategory.Menus, "A right-click menu for the element the caret is in",
            "<%parent%.ContextMenu>\n    <ContextMenu>\n        <MenuItem Header=\"$item=Copy$\" Command=\"ApplicationCommands.Copy\" />$end$\n    </ContextMenu>\n</%parent%.ContextMenu>", "right click popup menu"),
        new("ToolBar", "ToolBar", XamlToolboxCategory.Menus, "A toolbar in a tray",
            "<ToolBarTray>\n    <ToolBar>\n        <Button Content=\"$first=New$\" Command=\"{Binding $command=%command%$}\" />\n        <Separator />\n        <Button Content=\"$second=Save$\" />\n    </ToolBar>\n</ToolBarTray>$end$", "toolbar tray buttons"),
        new("StatusBar", "StatusBar", XamlToolboxCategory.Menus, "A status line with a busy indicator",
            "<StatusBar>\n    <StatusBarItem Content=\"$text=Ready$\" />\n    <Separator />\n    <StatusBarItem HorizontalAlignment=\"Right\">\n        <ProgressBar Width=\"120\" Height=\"12\" IsIndeterminate=\"{Binding $busy=%busy%$}\" />\n    </StatusBarItem>\n</StatusBar>$end$", "status footer"),
        // Shapes
        new("Rectangle", "Rectangle", XamlToolboxCategory.Shapes, "A filled rectangle",
            "<Rectangle Width=\"$width=100$\" Height=\"$height=50$\" Fill=\"$fill=SteelBlue$\" RadiusX=\"4\" RadiusY=\"4\" />$end$", "box shape"),
        new("Ellipse", "Ellipse", XamlToolboxCategory.Shapes, "A filled ellipse or circle",
            "<Ellipse Width=\"$width=50$\" Height=\"$height=50$\" Fill=\"$fill=SteelBlue$\" />$end$", "circle oval shape"),
        new("Path", "Path", XamlToolboxCategory.Shapes, "A shape from path markup",
            "<Path Data=\"$data=M 0,10 L 10,0 L 20,10 Z$\" Fill=\"$fill=SteelBlue$\" Stretch=\"Uniform\" Width=\"20\" Height=\"10\" />$end$", "geometry icon vector"),
        new("Line", "Line", XamlToolboxCategory.Shapes, "A straight line",
            "<Line X1=\"0\" Y1=\"0\" X2=\"$x2=100$\" Y2=\"$y2=0$\" Stroke=\"$stroke=Gray$\" StrokeThickness=\"1\" />$end$", "stroke"),
        // Patterns
        new("pattern:form-row", "Form row", XamlToolboxCategory.Patterns, "A label and a text box in a two-column Grid",
            "<Grid Margin=\"0,0,0,8\">\n    <Grid.ColumnDefinitions>\n        <ColumnDefinition Width=\"120\" />\n        <ColumnDefinition Width=\"*\" />\n    </Grid.ColumnDefinitions>\n    <Label Content=\"$label=%textLabel%$\" Target=\"{Binding ElementName=$box=%text%Box$}\" />\n    <TextBox x:Name=\"$box$\" Grid.Column=\"1\" Text=\"{Binding $path=%text%$, UpdateSourceTrigger=PropertyChanged}\" />\n</Grid>$end$", "form field label input"),
        new("pattern:master-detail", "Master/detail", XamlToolboxCategory.Patterns, "A list, a GridSplitter and the selected item's details",
            "<Grid>\n    <Grid.ColumnDefinitions>\n        <ColumnDefinition Width=\"$width=250$\" MinWidth=\"120\" />\n        <ColumnDefinition Width=\"Auto\" />\n        <ColumnDefinition Width=\"*\" />\n    </Grid.ColumnDefinitions>\n    <ListBox ItemsSource=\"{Binding $items=%items%$}\" SelectedItem=\"{Binding $current=%selected%$}\" DisplayMemberPath=\"$display=%itemText%$\" />\n    <GridSplitter Grid.Column=\"1\" Width=\"5\" HorizontalAlignment=\"Stretch\" ResizeBehavior=\"PreviousAndNext\" />\n    <ContentControl Grid.Column=\"2\" Content=\"{Binding $current$}\" Margin=\"8\" />$end$\n</Grid>", "master detail splitter list"),
        new("pattern:header-footer", "Header, content and footer", XamlToolboxCategory.Patterns, "A DockPanel with a title on top and buttons at the bottom",
            "<DockPanel>\n    <TextBlock DockPanel.Dock=\"Top\" Text=\"$header=Header$\" FontSize=\"18\" Margin=\"0,0,0,8\" />\n    <StackPanel DockPanel.Dock=\"Bottom\" Orientation=\"Horizontal\" HorizontalAlignment=\"Right\" Margin=\"0,8,0,0\">\n        <Button Content=\"$ok=OK$\" IsDefault=\"True\" MinWidth=\"80\" />\n    </StackPanel>\n    <Grid>\n        $end$\n    </Grid>\n</DockPanel>", "layout page dialog"),
        new("pattern:button-bar", "Button bar", XamlToolboxCategory.Patterns, "OK and Cancel aligned right",
            "<StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\">\n    <Button Content=\"$ok=OK$\" Command=\"{Binding $command=%command%$}\" IsDefault=\"True\" MinWidth=\"80\" Margin=\"0,0,8,0\" />\n    <Button Content=\"$cancel=Cancel$\" IsCancel=\"True\" MinWidth=\"80\" />\n</StackPanel>$end$", "ok cancel dialog buttons"),
        new("pattern:empty-list", "List with an empty message", XamlToolboxCategory.Patterns, "A ListBox that says so when it has no items",
            "<Grid>\n    <ListBox x:Name=\"$name=ItemsList$\" ItemsSource=\"{Binding $items=%items%$}\" DisplayMemberPath=\"$display=%itemText%$\" />\n    <TextBlock Text=\"$empty=Nothing here yet$\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" IsHitTestVisible=\"False\">\n        <TextBlock.Style>\n            <Style TargetType=\"TextBlock\">\n                <Setter Property=\"Visibility\" Value=\"Collapsed\" />\n                <Style.Triggers>\n                    <DataTrigger Binding=\"{Binding Items.Count, ElementName=$name$}\" Value=\"0\">\n                        <Setter Property=\"Visibility\" Value=\"Visible\" />\n                    </DataTrigger>\n                </Style.Triggers>\n            </Style>\n        </TextBlock.Style>\n    </TextBlock>\n</Grid>$end$", "empty state placeholder"),
        new("pattern:busy-overlay", "Busy overlay", XamlToolboxCategory.Patterns, "Dims the content and shows progress while a flag is true",
            "<Grid>\n    $end$\n    <Border Background=\"#80000000\">\n        <Border.Style>\n            <Style TargetType=\"Border\">\n                <Setter Property=\"Visibility\" Value=\"Collapsed\" />\n                <Style.Triggers>\n                    <DataTrigger Binding=\"{Binding $busy=%busy%$}\" Value=\"True\">\n                        <Setter Property=\"Visibility\" Value=\"Visible\" />\n                    </DataTrigger>\n                </Style.Triggers>\n            </Style>\n        </Border.Style>\n        <ProgressBar IsIndeterminate=\"True\" Width=\"200\" Height=\"6\" />\n    </Border>\n</Grid>", "loading spinner progress wait"),
    ];
}
