using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfStudio.PreviewHost.Demo;

/// <summary>
/// Uses controls the way a person would, without the mouse and the keyboard, which are the user's: a button runs its own
/// click, a box takes its text, and everything else gets the events a click would bring. A step that cannot be done
/// throws <see cref="InvalidOperationException"/> with the reason.
/// </summary>
internal static class DemoInput
{
    private static readonly DependencyPropertyKey? MouseOver = Key(typeof(UIElement), "IsMouseOverPropertyKey");
    private static readonly DependencyPropertyKey? Pressed = Key(typeof(ButtonBase), "IsPressedPropertyKey");
    private static readonly MethodInfo? ButtonClick = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo? MenuClick = typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
    private static readonly FieldInfo? ClickCount = typeof(MouseButtonEventArgs).GetField("_count", BindingFlags.Instance | BindingFlags.NonPublic);

    private static DependencyPropertyKey? Key(Type owner, string name) => owner.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as DependencyPropertyKey;

    /// <summary>Shows an element as it looks under the pointer. Where WPF has no way to say so it keeps its ordinary look.</summary>
    public static void Hover(FrameworkElement? element, bool over) => Mark(element, MouseOver, over);
    public static void Press(FrameworkElement? element, bool down) => Mark(element as ButtonBase, Pressed, down);

    private static void Mark(FrameworkElement? element, DependencyPropertyKey? key, bool value)
    {
        if (element is null || key is null) return;
        if (value) element.SetValue(key, true);
        else element.ClearValue(key);
    }

    public static void Click(FrameworkElement element, bool twice)
    {
        if (!element.IsEnabled) throw new InvalidOperationException("It is disabled.");
        switch (element)
        {
            case ButtonBase button when !twice && ButtonClick is not null:
                Invoke(ButtonClick, button);
                break;
            case MenuItem { HasItems: true } menu:
                menu.IsSubmenuOpen = !menu.IsSubmenuOpen;
                break;
            case MenuItem item when MenuClick is not null:
                Invoke(MenuClick, item);
                break;
            case ComboBox box:
                box.IsDropDownOpen = !box.IsDropDownOpen;
                break;
            case Expander expander:
                expander.SetCurrentValue(Expander.IsExpandedProperty, !expander.IsExpanded);
                break;
            default:
                // An item is selected by the click that opens it, too.
                if (element is ListBoxItem or TabItem or TreeViewItem or DataGridRow) SelectItem(element);
                Raise(element, 1);
                if (twice) Raise(element, 2);
                break;
        }
    }

    private static void SelectItem(FrameworkElement item)
    {
        if (item is TreeViewItem node) node.IsSelected = true;
        else Selector.SetIsSelected(item, true);
    }

    private static void Invoke(MethodInfo method, object target)
    {
        try { method.Invoke(target, null); }
        catch (TargetInvocationException exception) { throw new InvalidOperationException($"Its handler failed: {exception.GetBaseException().Message}", exception); }
    }

    private static void Raise(FrameworkElement element, int count)
    {
        try
        {
            foreach (var routed in new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent, Mouse.PreviewMouseUpEvent, Mouse.MouseUpEvent })
            {
                var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = routed, Source = element };
                if (count > 1) ClickCount?.SetValue(args, count);
                element.RaiseEvent(args);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException) { throw new InvalidOperationException($"Its handler failed: {exception.GetBaseException().Message}", exception); }
    }

    /// <summary>The box a step types into: the element itself, or the one inside it.</summary>
    public static FrameworkElement TextInput(FrameworkElement element) =>
        element is TextBox or PasswordBox or ComboBox { IsEditable: true } ? element
        : DemoTargets.Descendants(element).FirstOrDefault(child => child is TextBox { IsReadOnly: false } or PasswordBox)
            ?? throw new InvalidOperationException($"{element.GetType().Name} takes no text.");

    public static void SetText(FrameworkElement input, string text)
    {
        if (!input.IsEnabled || input is TextBox { IsReadOnly: true }) throw new InvalidOperationException("It does not take text now.");
        switch (input)
        {
            case TextBox box:
                box.SetCurrentValue(TextBox.TextProperty, text);
                box.CaretIndex = text.Length;
                break;
            case PasswordBox password:
                password.Password = text;
                break;
            case ComboBox combo:
                combo.SetCurrentValue(ComboBox.TextProperty, text);
                break;
        }
    }

    /// <summary>Hands the text on as leaving the box does, for a binding that waits for that.</summary>
    public static void CommitText(FrameworkElement input)
    {
        var property = input is TextBox ? TextBox.TextProperty : input is ComboBox ? ComboBox.TextProperty : null;
        if (property is not null) input.GetBindingExpression(property)?.UpdateSource();
    }

    /// <summary>The position of the item <paramref name="value"/> names in <paramref name="list"/>.</summary>
    public static int ItemIndex(ItemsControl list, string value)
    {
        string text = value.Trim();
        if (text.Length > 1 && text[0] == '#' && int.TryParse(text[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int position) && position >= 1 && position <= list.Items.Count) return position - 1;
        var items = Enumerable.Range(0, list.Items.Count).Select(index => DemoTargets.ItemText(list, index)).ToArray();
        int found = Array.FindIndex(items, item => item.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (found < 0) found = Array.FindIndex(items, item => DemoTargets.Contains(item, text));
        return found >= 0 ? found : throw new InvalidOperationException(items.Length == 0 ? "It has no items." : $"It has no item '{value}'. Its items are: {string.Join(", ", items.Take(12))}.");
    }

    public static TreeViewItem TreeItem(TreeView tree, string value)
    {
        return Search(tree) ?? throw new InvalidOperationException($"It has no visible item '{value}'.");

        TreeViewItem? Search(ItemsControl parent)
        {
            for (int index = 0; index < parent.Items.Count; index++)
            {
                if (parent.ItemContainerGenerator.ContainerFromIndex(index) is not TreeViewItem item) continue;
                if (DemoTargets.ItemText(parent, index).Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) return item;
                if (item.IsExpanded && Search(item) is { } below) return below;
            }
            return null;
        }
    }

    public static FrameworkElement? Container(ItemsControl list, int index)
    {
        if (list is ListBox box) box.ScrollIntoView(box.Items[index]);
        else if (list is DataGrid grid) grid.ScrollIntoView(grid.Items[index]);
        list.UpdateLayout();
        return list.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
    }

    public static void Expand(FrameworkElement element, bool expand)
    {
        switch (element)
        {
            case Expander expander:
                expander.SetCurrentValue(Expander.IsExpandedProperty, expand);
                break;
            case TreeViewItem item:
                item.SetCurrentValue(TreeViewItem.IsExpandedProperty, expand);
                break;
            case ComboBox box:
                box.SetCurrentValue(ComboBox.IsDropDownOpenProperty, expand);
                break;
            case MenuItem menu:
                menu.SetCurrentValue(MenuItem.IsSubmenuOpenProperty, expand);
                break;
            default:
                if (UIElementAutomationPeer.CreatePeerForElement(element)?.GetPattern(PatternInterface.ExpandCollapse) is not IExpandCollapseProvider provider)
                    throw new InvalidOperationException($"{element.GetType().Name} cannot be expanded.");
                if (expand) provider.Expand();
                else provider.Collapse();
                break;
        }
    }

    public static ScrollViewer Scroller(FrameworkElement element) =>
        element as ScrollViewer ?? DemoTargets.Descendants(element).OfType<ScrollViewer>().FirstOrDefault(viewer => viewer.ScrollableHeight > 0) ?? Above(element)
            ?? throw new InvalidOperationException($"{element.GetType().Name} has nothing to scroll.");

    private static ScrollViewer? Above(DependencyObject? element)
    {
        for (; element is not null; element = VisualTreeHelper.GetParent(element))
            if (element is ScrollViewer { ScrollableHeight: > 0 } viewer) return viewer;
        return null;
    }

    public static void PressKey(FrameworkElement element, string name)
    {
        if (!Enum.TryParse(name.Trim(), ignoreCase: true, out Key key) || key == System.Windows.Input.Key.None) throw new InvalidOperationException($"'{name}' is not the name of a key, such as Enter, Tab, Down or F2.");
        if (PresentationSource.FromVisual(element) is not { } source) throw new InvalidOperationException("It is not on the screen.");
        try
        {
            foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent, Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent })
                element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = routed });
        }
        catch (Exception exception) when (exception is not OutOfMemoryException) { throw new InvalidOperationException($"Its handler failed: {exception.GetBaseException().Message}", exception); }
    }

    /// <summary>
    /// A property that a step sets, of an element or of the view's data. Numbers can be walked to the new value;
    /// everything else changes at once.
    /// </summary>
    public sealed class Setting
    {
        private readonly object _owner;
        private readonly PropertyDescriptor _property;
        private readonly DependencyProperty? _dependency;
        private readonly object? _value;
        private readonly double? _from, _to;

        public Setting(object owner, string name, string text)
        {
            string[] path = name.Split('.');
            // "Customer.Name" of the data is the name of its customer.
            foreach (string part in path.Take(path.Length - 1))
                owner = Property(owner, part).GetValue(owner) ?? throw new InvalidOperationException($"{part} is empty, so its {path[path.Length - 1]} cannot be set.");
            _owner = owner;
            _property = Property(owner, path[path.Length - 1]);
            _dependency = DependencyPropertyDescriptor.FromProperty(_property)?.DependencyProperty;
            if (_property.IsReadOnly) throw new InvalidOperationException($"{name} of {owner.GetType().Name} cannot be set.");
            Type type = Nullable.GetUnderlyingType(_property.PropertyType) ?? _property.PropertyType;
            try { _value = type == typeof(string) || type == typeof(object) ? text : DesignSampleValues.Parse(text, type) ?? _property.Converter.ConvertFromInvariantString(text); }
            catch (Exception exception) when (exception is not OutOfMemoryException) { throw new InvalidOperationException($"'{text}' is not a value for {name}, a {DesignSampleValues.TypeName(type)}.", exception); }
            if (type == typeof(double) && _property.GetValue(owner) is double current && !double.IsNaN(current) && !double.IsInfinity(current) && _value is double wanted)
            {
                _from = current;
                _to = wanted;
            }
        }

        public bool IsGradual => _from is not null;

        private static PropertyDescriptor Property(object owner, string name) =>
            TypeDescriptor.GetProperties(owner).Find(name, ignoreCase: true) ?? throw new InvalidOperationException($"{owner.GetType().Name} has no property {name}.");

        public void Apply(double progress) => Write(progress < 1 && _from is { } from && _to is { } to ? from + (to - from) * progress : _value);

        private void Write(object? value)
        {
            try
            {
                // The current value changes and the view's binding stays, as when a person moves a slider.
                if (_dependency is not null && _owner is DependencyObject target) target.SetCurrentValue(_dependency, value);
                else _property.SetValue(_owner, value);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException) { throw new InvalidOperationException($"{_property.Name} did not take the value: {exception.GetBaseException().Message}", exception); }
        }
    }
}
