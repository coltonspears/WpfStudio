using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost.Demo;

/// <summary>Finds the elements a usage video works with by the names its steps give them, and lists what there is to name.</summary>
internal sealed class DemoTargets(PreviewScene scene)
{
    /// <summary>The name a step gives the view's data context.</summary>
    public const string Data = "data";
    private const int MaximumTargets = 80;
    private const int MaximumOptions = 30;

    /// <summary>The visual roots of the open popups of this view: drop-downs, menus and tooltips have windows of their own.</summary>
    public IEnumerable<FrameworkElement> Popups()
    {
        foreach (PresentationSource source in PresentationSource.CurrentSources)
            if (source is HwndSource { IsDisposed: false } window && window.CheckAccess() && !ReferenceEquals(window, scene.Surface)
                && window.RootVisual is FrameworkElement { IsVisible: true } root && root.GetType().Name == "PopupRoot")
                yield return root;
    }

    private IEnumerable<FrameworkElement> Elements()
    {
        // What is in front is what a viewer would take a name to mean.
        foreach (var popup in Popups().ToArray())
            foreach (var element in Descendants(popup)) yield return element;
        if (scene.Viewport is not { } viewport) yield break;
        foreach (var element in Descendants(viewport)) yield return element;
    }

    public static IEnumerable<FrameworkElement> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is UIElement { IsVisible: false }) continue;
            if (child is FrameworkElement element) yield return element;
            foreach (var below in Descendants(child)) yield return below;
        }
    }

    /// <summary>Whether an element is a part inside a framework control, such as the button of a combo box, which nobody would name.</summary>
    internal static bool IsPart(FrameworkElement element) =>
        element.TemplatedParent is Control owner && owner is not (UserControl or Window) && DesignSampleFactory.IsFramework(owner.GetType().Assembly);

    /// <summary>The text an element shows, or is described with.</summary>
    public static string? TextOf(FrameworkElement element)
    {
        string? own = element switch
        {
            TextBlock block => block.Text,
            TextBox box => box.Text,
            PasswordBox => null,
            HeaderedContentControl { Header: string header } => header,
            HeaderedItemsControl { Header: string header } => header,
            ContentControl { Content: string content } => content,
            AccessText access => access.Text,
            _ => null
        };
        if (string.IsNullOrWhiteSpace(own)) own = AutomationProperties.GetName(element);
        if (string.IsNullOrWhiteSpace(own) && element is ContentControl or HeaderedItemsControl && element is not (UserControl or Window))
            own = Descendants(element).OfType<TextBlock>().Select(block => block.Text).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
        if (string.IsNullOrWhiteSpace(own) && element is ButtonBase && element.ToolTip is string hint) own = hint;
        return string.IsNullOrWhiteSpace(own) ? null : Plain(own!);
    }

    /// <summary>Text as it is read: on one line, and without the underscore that marks an access key.</summary>
    private static string Plain(string text)
    {
        string line = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        int mark = line.IndexOf('_');
        if (mark >= 0 && mark + 1 < line.Length && line[mark + 1] != '_') line = line.Remove(mark, 1);
        return line.Length <= 120 ? line : line[..119] + "\u2026";
    }

    /// <summary>The element <paramref name="name"/> stands for, or null.</summary>
    public FrameworkElement? Find(string name)
    {
        var (text, position) = Ordinal(name.Trim());
        if (text.Length == 0) return null;
        if (text.Equals("view", StringComparison.OrdinalIgnoreCase) && (Control() ?? scene.Root) is { } view) return view;
        var all = Elements().ToArray();
        var named = all.Where(element => !IsPart(element)).ToArray();
        bool Same(string? value) => string.Equals(value?.TrimEnd('\u2026', ':', ' '), text.TrimEnd('\u2026', ':', ' '), StringComparison.OrdinalIgnoreCase);
        return Pick(named.Where(element => Same(element.Name)))
            ?? Pick(named.Where(element => Same(AutomationProperties.GetAutomationId(element))))
            ?? Pick(named.Where(element => Actions(element).Count > 0 && Same(TextOf(element))))
            ?? Pick(named.Where(element => Same(TextOf(element))))
            ?? Pick(named.Where(element => element.GetType().Name.Equals(text, StringComparison.OrdinalIgnoreCase)))
            ?? Pick(named.Where(element => Actions(element).Count > 0 && Contains(TextOf(element), text)))
            ?? Pick(named.Where(element => Contains(TextOf(element), text)))
            ?? Pick(all.Where(element => Same(element.Name)));

        FrameworkElement? Pick(IEnumerable<FrameworkElement> candidates) => candidates.Skip(position - 1).FirstOrDefault();
    }

    internal static bool Contains(string? value, string text) => text.Length > 2 && value?.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>"Save#2" is the second Save.</summary>
    private static (string Text, int Position) Ordinal(string name)
    {
        int mark = name.LastIndexOf('#');
        return mark > 0 && int.TryParse(name[(mark + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int position) && position > 0
            ? (name[..mark].Trim(), position) : (name, 1);
    }

    /// <summary>A name that <see cref="Find"/> takes back to <paramref name="element"/>.</summary>
    public string NameOf(FrameworkElement element)
    {
        foreach (string? candidate in new[] { element.Name, AutomationProperties.GetAutomationId(element), element is TextBox ? AutomationProperties.GetName(element) : TextOf(element) })
            if (!string.IsNullOrWhiteSpace(candidate) && candidate!.Length <= 60 && ReferenceEquals(Find(candidate), element)) return candidate;
        string type = element.GetType().Name;
        for (int position = 1; position <= 200; position++)
        {
            string name = position == 1 ? type : type + "#" + position.ToString(CultureInfo.InvariantCulture);
            var found = Find(name);
            if (found is null) break;
            if (ReferenceEquals(found, element)) return name;
        }
        return type;
    }

    public static IReadOnlyList<PreviewDemoAction> Actions(FrameworkElement element) => element switch
    {
        ComboBox { IsEditable: true } => [PreviewDemoAction.Select, PreviewDemoAction.Type, PreviewDemoAction.Expand],
        ComboBox => [PreviewDemoAction.Select, PreviewDemoAction.Expand],
        TabControl or ListBox or DataGrid => [PreviewDemoAction.Select, PreviewDemoAction.Scroll],
        Selector => [PreviewDemoAction.Select],
        TreeView => [PreviewDemoAction.Select, PreviewDemoAction.Scroll],
        Expander or TreeViewItem => [PreviewDemoAction.Expand, PreviewDemoAction.Collapse],
        MenuItem => [PreviewDemoAction.Click, PreviewDemoAction.Expand],
        ButtonBase or ListBoxItem or TabItem or DataGridRow => [PreviewDemoAction.Click],
        TextBoxBase or PasswordBox or DatePicker => [PreviewDemoAction.Type],
        RangeBase and not ProgressBar and not ScrollBar => [PreviewDemoAction.Set],
        ScrollViewer { ScrollableHeight: > 0 } => [PreviewDemoAction.Scroll],
        _ => []
    };

    private static string? StateOf(FrameworkElement element) => element switch
    {
        ToggleButton toggle => toggle.IsChecked switch { true => "checked", false => "not checked", _ => "indeterminate" },
        Expander expander => expander.IsExpanded ? "expanded" : "collapsed",
        RangeBase range => string.Format(CultureInfo.InvariantCulture, "{0:0.##} of {1:0.##} to {2:0.##}", range.Value, range.Minimum, range.Maximum),
        Selector { SelectedIndex: >= 0 } selector => "selected: " + ItemText(selector, selector.SelectedIndex),
        UIElement { IsEnabled: false } => "disabled",
        _ => null
    };

    /// <summary>What an item shows, whether its container exists or not.</summary>
    public static string ItemText(ItemsControl list, int index)
    {
        object item = list.Items[index];
        if (item is FrameworkElement own && TextOf(own) is { } text) return text;
        if (list.DisplayMemberPath is { Length: > 0 } path && TypeDescriptor.GetProperties(item)[path]?.GetValue(item) is { } member) return Plain(Convert.ToString(member, CultureInfo.CurrentCulture) ?? "");
        if (list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container
            && Descendants(container).OfType<TextBlock>().Select(block => block.Text).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) is { } shown) return Plain(shown);
        return Plain(Convert.ToString(item, CultureInfo.CurrentCulture) ?? "");
    }

    public PreviewDemoDescription Describe()
    {
        var targets = new List<PreviewDemoTarget>();
        foreach (var element in Elements())
        {
            if (targets.Count >= MaximumTargets) break;
            var actions = Actions(element);
            // Items are the options of their list, and a named element can at least be pointed at.
            if (IsPart(element) || element is ListBoxItem or DataGridRow or TabItem || actions.Count == 0 && string.IsNullOrEmpty(element.Name)) continue;
            if (ReferenceEquals(element, scene.Viewport) || element.ActualWidth < 1 || element.ActualHeight < 1) continue;
            var options = element is Selector selector && selector.Items.Count > 0
                ? Enumerable.Range(0, Math.Min(selector.Items.Count, MaximumOptions)).Select(index => ItemText(selector, index)).ToArray() : null;
            targets.Add(new(NameOf(element), element.GetType().Name, actions.Count == 0 ? [PreviewDemoAction.Point] : actions, Bounds(element), TextOf(element), StateOf(element), options));
        }
        var control = Control();
        return new(scene.Version, true, control?.GetType().FullName ?? scene.Root?.GetType().FullName, targets,
            control is null ? null : OwnProperties(control), scene.Root?.DataContext is { } data ? DataProperties(data) : null);
    }

    /// <summary>The project's own control that is shown: the view itself, or the one on a sample page. A view that only contains some is none.</summary>
    private FrameworkElement? Control()
    {
        static bool IsOwn(FrameworkElement element) => !DesignSampleFactory.IsFramework(element.GetType().Assembly) && !ReferenceEquals(element.GetType().Assembly, typeof(DemoTargets).Assembly);
        return scene.Root is null ? null : IsOwn(scene.Root) ? scene.Root : scene.Root is UserControl or Page or Window ? null : Descendants(scene.Root).FirstOrDefault(IsOwn);
    }

    private static List<PreviewDemoProperty> OwnProperties(FrameworkElement control)
    {
        var properties = new List<PreviewDemoProperty>();
        for (Type? type = control.GetType(); type is not null && !DesignSampleFactory.IsFramework(type.Assembly); type = type.BaseType)
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                if (field.FieldType == typeof(DependencyProperty) && field.GetValue(null) is DependencyProperty { ReadOnly: false } property && properties.Count < 60)
                    properties.Add(new(property.Name, DesignSampleValues.TypeName(property.PropertyType), Show(control.GetValue(property)), OptionsOf(property.PropertyType)));
        return properties;
    }

    private static List<PreviewDemoProperty> DataProperties(object data)
    {
        var properties = new List<PreviewDemoProperty>();
        foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(data))
        {
            Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (property.IsReadOnly || properties.Count >= 60 || !(type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime))) continue;
            // A getter is project code, and the object may never have run its constructor.
            try { properties.Add(new(property.Name, DesignSampleValues.TypeName(type), Show(property.GetValue(data)), OptionsOf(type))); }
            catch (Exception) { }
        }
        return properties;
    }

    private static string Show(object? value) => Plain(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
    private static string[]? OptionsOf(Type type) => type.IsEnum ? [.. Enum.GetNames(type).Take(MaximumOptions)] : null;

    private PreviewBounds Bounds(FrameworkElement element)
    {
        var bounds = BoundsOf(element) ?? Rect.Empty;
        return bounds.IsEmpty ? new(0, 0, 0, 0) : new(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    /// <summary>Where an element is in the view, also when it is in a popup, or null when it is nowhere.</summary>
    public Rect? BoundsOf(FrameworkElement element)
    {
        if (scene.Viewport is not { } viewport) return null;
        var size = new Rect(element.RenderSize);
        if (ReferenceEquals(element, viewport)) return size;
        if (viewport.IsAncestorOf(element)) return element.TransformToAncestor(viewport).TransformBounds(size);
        if (PresentationSource.FromVisual(element)?.RootVisual is FrameworkElement popup && popup.IsAncestorOf(element))
        {
            var bounds = element.TransformToAncestor(popup).TransformBounds(size);
            bounds.Offset((Vector)PopupPosition(popup));
            return bounds;
        }
        return null;
    }

    /// <summary>
    /// Where a popup is relative to the view. While the view is not on the screen Windows keeps its popups at the
    /// screen's edge, so their place is worked out from what they were asked for.
    /// </summary>
    public Point PopupPosition(FrameworkElement popup, Point? pointer = null)
    {
        if (scene.Viewport is not { } viewport) return default;
        if (viewport.PointToScreen(default) is { X: > -20000 } && scene.Surface is { } surface && PreviewNativeMethods.GetParent(surface.Handle) != 0)
        {
            var offset = popup.PointToScreen(default) - viewport.PointToScreen(default);
            var toUnits = surface.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            return (Point)toUnits.Transform(offset);
        }
        var (placement, target, horizontal, vertical, custom) = Placement(popup);
        target ??= viewport;
        var bounds = BoundsOf(target) ?? new Rect(viewport.RenderSize);
        Size size = popup.RenderSize;
        Point origin = placement switch
        {
            PlacementMode.Top => new(bounds.Left, bounds.Top - size.Height),
            PlacementMode.Right => new(bounds.Right, bounds.Top),
            PlacementMode.Left => new(bounds.Left - size.Width, bounds.Top),
            PlacementMode.Center => new(bounds.Left + (bounds.Width - size.Width) / 2, bounds.Top + (bounds.Height - size.Height) / 2),
            PlacementMode.Relative or PlacementMode.RelativePoint => bounds.TopLeft,
            PlacementMode.Mouse or PlacementMode.MousePoint => pointer ?? new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2),
            PlacementMode.Custom when custom?.Invoke(size, bounds.Size, new Point(horizontal, vertical)) is { Length: > 0 } places => bounds.TopLeft + (Vector)places[0].Point,
            _ => bounds.BottomLeft
        };
        return placement == PlacementMode.Custom ? origin : new(origin.X + horizontal, origin.Y + vertical);
    }

    private static (PlacementMode Mode, FrameworkElement? Target, double Horizontal, double Vertical, CustomPopupPlacementCallback? Custom) Placement(FrameworkElement root)
    {
        foreach (var element in Descendants(root))
        {
            if (element is ContextMenu menu) return (menu.Placement, menu.PlacementTarget as FrameworkElement, menu.HorizontalOffset, menu.VerticalOffset, menu.CustomPopupPlacementCallback);
            if (element is ToolTip tip) return (tip.Placement, tip.PlacementTarget as FrameworkElement, tip.HorizontalOffset, tip.VerticalOffset, tip.CustomPopupPlacementCallback);
            if (LogicalTreeHelper.GetParent(element) is Popup popup)
                return (popup.Placement, popup.PlacementTarget as FrameworkElement ?? VisualTreeHelper.GetParent(popup) as FrameworkElement ?? popup.TemplatedParent as FrameworkElement,
                    popup.HorizontalOffset, popup.VerticalOffset, popup.CustomPopupPlacementCallback);
        }
        return (PlacementMode.Bottom, null, 0, 0, null);
    }
}
