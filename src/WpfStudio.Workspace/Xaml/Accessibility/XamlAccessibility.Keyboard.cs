using System.Globalization;
using WpfStudio.Core.Accessibility;
using static WpfStudio.Workspace.Xaml.XamlInspections;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

internal static partial class XamlAccessibility
{
    internal static readonly string[] KeyHolders = ["Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "Label", "MenuItem", "TabItem", "Expander", "GroupBox"];
    /// <summary>Where access keys are looked up: Alt and a key acts within the nearest of these.</summary>
    private static readonly HashSet<string> KeyScopes = new(StringComparer.Ordinal) { "Window", "UserControl", "Page", "Popup", "ContextMenu", "ToolTip", "TabItem", "Menu" };

    private static readonly string[] NotFocusable = ["Border", "Grid", "StackPanel", "DockPanel", "WrapPanel", "Canvas", "UniformGrid", "TextBlock", "Image", "Path",
        "Rectangle", "Ellipse", "Line", "Polyline", "Polygon", "Viewbox", "Label"];

    private static readonly string[] MouseEvents = ["MouseLeftButtonDown", "MouseLeftButtonUp", "MouseDown", "MouseUp", "PreviewMouseLeftButtonDown",
        "PreviewMouseLeftButtonUp", "PreviewMouseDown", "PreviewMouseUp"];

    private static readonly string[] KeyEvents = ["KeyDown", "KeyUp", "PreviewKeyDown", "PreviewKeyUp", "TextInput", "PreviewTextInput"];
    // Handlers for gestures that only make sense with a pointer: dragging a window, a splitter or a thumb has its keyboard way elsewhere.
    private static readonly string[] PointerGestures = ["drag", "move", "resize", "splitter", "capture", "thumb", "scroll", "pan"];

    private static readonly string[] Operable = ["Button", "ToggleButton", "CheckBox", "RadioButton", "TextBox", "PasswordBox", "ComboBox", "Slider", "ListBox",
        "ListView", "DataGrid", "TreeView", "Hyperlink", "DatePicker", "Expander", "TabControl", "RichTextBox"];

    /// <summary>Controls whose default template shows no keyboard focus: the focus visual is all there is.</summary>
    private static readonly HashSet<string> FocusByVisualOnly = new(StringComparer.Ordinal)
        { "Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "ListBoxItem", "ListViewItem", "TreeViewItem", "ComboBoxItem", "TabItem", "Hyperlink", "Expander" };

    private static readonly string[] FocusProperties = ["IsKeyboardFocused", "IsFocused", "IsKeyboardFocusWithin", "IsFocusWithin", "IsSelectionActive"];

    // ------------------------------------------------------------------ WSA005

    private static IEnumerable<(Element, Finding)> DuplicateAccessKeys(Document document)
    {
        var seen = new Dictionary<(Element Scope, char Key), (Element Element, string Text)>();
        foreach (var element in document.OfKind(KeyHolders))
        {
            if (IsResource(element) || InTemplate(element) || KeyText(document, element) is not { } source || AccessKey(source.Text, out _) is not { } key) continue;
            if (KeyScope(document, element) is not { } scope) continue;
            if (seen.TryGetValue((scope, key), out var first))
            {
                var line = document.Text.AsSpan(0, first.Element.Start).Count('\n') + 1;
                var message = $"Alt+{key} is also the access key of \"{first.Text.Replace("_", "", StringComparison.Ordinal)}\" on line {line.ToString(CultureInfo.InvariantCulture)}: "
                    + "pressing it moves between them instead of acting. Pick another letter.";
                yield return (element, source.Attribute is { } attribute ? At(AccessibilityRules.DuplicateAccessKey, message, attribute, "Warning")
                    : At(AccessibilityRules.DuplicateAccessKey, message, element, "Warning"));
            }
            else seen[(scope, key)] = (element, source.Text);
        }
    }

    /// <summary>
    /// The scope an element's access key is looked up in: the items of one menu, or everything else of one window, user control,
    /// popup or tab. Null when it cannot be told.
    /// </summary>
    internal static Element? KeyScope(Document document, Element element)
    {
        if (document.Kind(element) == "MenuItem")
        {
            var parent = element.Parent;
            while (parent is not null && parent.LocalName.Contains('.')) parent = parent.Parent;
            return parent;
        }
        Element? last = null;
        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent.LocalName.Contains('.')) continue;
            if (document.Kind(parent) is { } kind && KeyScopes.Contains(kind)) return parent;
            last = parent;
        }
        return last ?? element;
    }

    // ------------------------------------------------------------------ WSA006

    private static IEnumerable<(Element, Finding)> MouseOnly(Document document)
    {
        foreach (var element in document.OfKind(NotFocusable))
        {
            // In an item template the item's container takes the focus, and its keyboard handling may be the list's: unknown.
            if (IsResource(element) || InTemplate(element) || IsTrue(Property(element, "Focusable")) || Property(element, "Focusable") is { } focusable && IsMarkup(focusable.Value.Text)) continue;
            if (IsHidden(element) || element.Attributes.Any(attribute => KeyEvents.Contains(SplitName(attribute.Name).Local))) continue;
            var bindings = PropertyElement(element, "InputBindings");
            if (bindings is not null && bindings.Children.Any(child => child.LocalName == "KeyBinding")) continue;
            var kind = document.Kind(element)!;
            var handler = element.Attributes.FirstOrDefault(attribute => MouseEvents.Contains(attribute.Name) && !IsMarkup(attribute.Value.Text)
                && !PointerGestures.Any(word => attribute.Value.Text.Contains(word, StringComparison.OrdinalIgnoreCase)));
            if (handler is not null)
            {
                yield return (element, At(AccessibilityRules.MouseOnly,
                    $"Only a mouse can use this {Words(kind)}: it handles {handler.Name} but cannot take keyboard focus. Use a Button, or set Focusable=\"True\" and handle a key.", handler, "Warning"));
                continue;
            }
            if (bindings?.Children.FirstOrDefault(child => child.LocalName == "MouseBinding") is { } mouse)
                yield return (element, At(AccessibilityRules.MouseOnly,
                    $"Only a mouse can use this {Words(kind)}: it has a MouseBinding but cannot take keyboard focus. Use a Button with the same command, or add a KeyBinding.", mouse, "Warning"));
        }
    }

    // ------------------------------------------------------------------ WSA007

    private static IEnumerable<(Element, Finding)> FocusRemoved(Document document)
    {
        foreach (var element in document.OfKind(Operable))
        {
            if (IsResource(element) || InTemplate(element) || IsFalse(Property(element, "IsEnabled")) || IsHidden(element)) continue;
            var kind = document.Kind(element)!;
            if (IsFalse(Property(element, "Focusable")) is true && Property(element, "Focusable") is { } focusable)
                yield return (element, At(AccessibilityRules.FocusRemoved, $"Tab skips this {Words(kind)}: Focusable is False, so the keyboard cannot reach it. Remove it, or give its action a shortcut.", focusable, "Info"));
            // Arrow keys still reach a control of a toolbar, a menu or a list that only leaves the tab order.
            else if (Property(element, "IsTabStop") is { } tabStop && IsFalse(tabStop) && !InArrowContainer(document, element))
                yield return (element, At(AccessibilityRules.FocusRemoved, $"Tab skips this {Words(kind)}: IsTabStop is False, so the keyboard cannot reach it. Remove it, or give its action a shortcut.", tabStop, "Info"));
        }
        // Styles that take focus away from every control they apply to.
        foreach (var setter in Setters(document, "Focusable", "False"))
        {
            if (StyleKind(document, setter.Style) is not { } kind || !Operable.Contains(kind) || InTemplate(setter.Style)) continue;
            yield return (setter.Element, At(AccessibilityRules.FocusRemoved, $"Tab skips every {Words(kind)} this style applies to: it sets Focusable to False. Remove the setter, or give their actions shortcuts.", setter.Element, "Info"));
        }
    }

    private static bool InArrowContainer(Document document, Element element)
    {
        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
            if (document.Kind(parent) is "ToolBar" or "StatusBar" or "Menu" or "ListBox" or "ListView" or "TreeView" or "ItemsControl" or "TabControl") return true;
        return false;
    }

    // ------------------------------------------------------------------ WSA008

    private static IEnumerable<(Element, Finding)> FocusVisualRemoved(Document document)
    {
        foreach (var element in document.Elements)
        {
            if (Property(element, "FocusVisualStyle") is not { } attribute || !IsNull(element, attribute.Value.Text)) continue;
            if (document.Kind(element) is not { } kind || IsResource(element) || InControlTemplate(element)) continue;
            // A style or template of its own may show focus; one written inline is read.
            if (Property(element, "Style") is not null || Property(element, "Template") is not null) continue;
            var inline = PropertyElement(element, "Template") ?? PropertyElement(element, "Style");
            if (inline is not null ? ShowsFocus(inline) : !FocusByVisualOnly.Contains(kind) || document.IsCustom(element)) continue;
            yield return (element, At(AccessibilityRules.FocusVisualRemoved,
                $"Keyboard users cannot see when this {Words(kind)} has focus: its focus visual is removed and nothing else shows focus. Keep it, or add a trigger on IsKeyboardFocused.", attribute, "Info"));
        }
        foreach (var setter in Setters(document, "FocusVisualStyle", null))
        {
            if (!IsNull(setter.Element, setter.Value)) continue;
            if (ShowsFocus(setter.Style)) continue;
            var template = setter.Style.Children.FirstOrDefault(child => child.LocalName == "Setter" && Property(child, "Property")?.Value.Text.Trim() is "Template" or "Control.Template");
            bool inlineTemplate = template is not null && PropertyElement(template, "Value") is not null;
            // A template from a resource, or a base style, may show focus.
            if (template is not null && !inlineTemplate || template is null && (Property(setter.Style, "BasedOn") is not null || StyleKind(document, setter.Style) is not { } kind || !FocusByVisualOnly.Contains(kind))) continue;
            var target = StyleKind(document, setter.Style) ?? "control";
            yield return (setter.Element, At(AccessibilityRules.FocusVisualRemoved,
                $"Keyboard users cannot see which {Words(target)} has focus: this style removes the focus visual and its template shows focus nowhere else. Add a trigger on IsKeyboardFocused.", setter.Element, "Info"));
        }
    }

    private static bool IsNull(Element owner, string value) => ParseExtension(value) is { IsComplete: true } extension && IsExtension(owner, extension, Language, "Null");

    /// <summary>Whether anything below <paramref name="root"/> changes the look on keyboard focus: a trigger, a condition or a Focused visual state.</summary>
    private static bool ShowsFocus(Element root)
    {
        var pending = new Stack<Element>(root.Children);
        while (pending.TryPop(out var element))
        {
            if (element.LocalName is "Trigger" or "Condition" && Property(element, "Property")?.Value.Text.Trim() is { } property
                && FocusProperties.Any(name => property == name || property.EndsWith("." + name, StringComparison.Ordinal))) return true;
            if (element.LocalName is "DataTrigger" or "Condition" && Property(element, "Binding")?.Value.Text is { } binding && FocusProperties.Any(name => binding.Contains(name, StringComparison.Ordinal))) return true;
            if (element.LocalName == "VisualState" && NameOf(element) is "Focused" or "KeyboardFocused" or "FocusedKeyboard" or "PointerFocused") return true;
            if (element.LocalName == "EventTrigger" && Property(element, "RoutedEvent")?.Value.Text.Contains("GotKeyboardFocus", StringComparison.Ordinal) == true) return true;
            foreach (var child in element.Children) pending.Push(child);
        }
        return false;
    }

    /// <summary>A Setter of a Style, with the value it sets when that is written as an attribute.</summary>
    internal sealed record StyleSetter(Element Element, Element Style, string Value);

    private static IEnumerable<StyleSetter> Setters(Document document, string property, string? value)
    {
        foreach (var setter in document.Elements)
        {
            if (setter.LocalName != "Setter" || NamespaceOf(setter) != Presentation || setter.Parent is not { } style || style.LocalName != "Style") continue;
            if (Property(setter, "Property")?.Value.Text.Trim() is not { } name || (name != property && !name.EndsWith("." + property, StringComparison.Ordinal))) continue;
            if (Property(setter, "TargetName") is not null || Property(setter, "Value")?.Value.Text is not { } written) continue;
            if (value is not null && !written.Trim().Equals(value, StringComparison.OrdinalIgnoreCase)) continue;
            yield return new(setter, style, written);
        }
    }

    /// <summary>The control a Style is for, from <c>TargetType="Button"</c> or <c>{x:Type Button}</c>.</summary>
    internal static string? StyleKind(Document document, Element style)
    {
        if (Property(style, "TargetType")?.Value.Text.Trim() is not { Length: > 0 } target) return null;
        if (IsMarkup(target))
        {
            if (ParseExtension(target) is not { IsComplete: true } extension || !IsExtension(style, extension, Language, "Type")) return null;
            target = (extension.Argument("TypeName") ?? extension.Positional)?.Value.Trim() ?? "";
        }
        var (prefix, local) = SplitName(target);
        return prefix.Length == 0 || style.LookupNamespace(prefix) == Presentation ? local : null;
    }
}
