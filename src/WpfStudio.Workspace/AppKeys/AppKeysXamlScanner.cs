using System.Globalization;
using WpfStudio.Workspace.Xaml;
using static WpfStudio.Workspace.AppKeys.AppKeysGestureText;
using static WpfStudio.Workspace.Xaml.XamlSyntax;
using Markup = WpfStudio.Workspace.Xaml.XamlAccessibility;

namespace WpfStudio.Workspace.AppKeys;

/// <summary>
/// Reads the keys one XAML file defines: <c>KeyBinding</c>s and <c>MouseBinding</c>s with their scope and command,
/// <c>CommandBinding</c>s, menu items' <c>InputGestureText</c>, access keys, and the controls that handle keys themselves. It
/// reports what can be told from the file alone: gestures WPF refuses or cannot read, a letter bound without a modifier, a
/// top-level menu item without an access key and two equal access keys in one scope. Nothing is executed.
/// </summary>
internal static class AppKeysXamlScanner
{
    private static readonly HashSet<string> KeyHolders = new(StringComparer.Ordinal)
        { "Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "Label", "MenuItem", "TabItem", "Expander", "GroupBox" };

    private static readonly HashSet<string> Headered = new(StringComparer.Ordinal) { "MenuItem", "TabItem", "Expander", "GroupBox" };
    /// <summary>Where WPF looks up access keys: Alt and a letter acts within the nearest of these (a menu item within its menu level).</summary>
    private static readonly HashSet<string> KeyScopes = new(StringComparer.Ordinal) { "Window", "UserControl", "Page", "Popup", "ContextMenu", "ToolTip", "TabItem", "Menu" };

    private static readonly HashSet<string> MarkupNamespaces = new(StringComparer.Ordinal)
        { Presentation, Language, Design, "http://schemas.openxmlformats.org/markup-compatibility/2006" };

    internal static AppKeysFileScan Scan(string path, string text, CancellationToken token) => Scan(path, text, Read(text, token), token);

    internal static AppKeysFileScan Scan(string path, string text, IReadOnlyList<Element> elements, CancellationToken token)
    {
        var scan = new AppKeysFileScan(path);
        if (elements.Count == 0) return scan;
        var root = elements[0];
        while (root.Parent is not null) root = root.Parent;
        var className = Markup.LanguageAttribute(root, "Class")?.Value.Text.Trim();
        scan.ClassName = string.IsNullOrEmpty(className) ? null : className;
        scan.RootKind = root.LocalName;
        scan.RootName = scan.ClassName is { } name ? name[(name.LastIndexOf('.') + 1)..] : root.LocalName;
        new Reader(scan, text, root, elements, token).Run();
        return scan;
    }

    /// <summary>Reads a menu item's text as a gesture: null for a chord ("Ctrl+K, Ctrl+D"), plain words, or no key at all.</summary>
    internal static AppKeysGesture? MenuGesture(string text) =>
        !text.Contains(',', StringComparison.Ordinal) && TryParseKeyGesture(text, out var gesture, out _) && gesture.Key != 0 ? gesture : null;

    private sealed class Reader(AppKeysFileScan scan, string text, Element root, IReadOnlyList<Element> elements, CancellationToken token)
    {
        private readonly AppKeysLines _lines = new(text);
        private readonly Dictionary<Element, int> _owners = [];
        private readonly List<(Element Element, AppKeysControl Control)> _controls = [];
        private readonly HashSet<Element> _consumed = [];
        private readonly Dictionary<(Element Scope, AppKeysGesture Key), (Element Element, string Text)> _accessKeys = [];

        public void Run()
        {
            for (var i = 0; i < elements.Count; i++)
            {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var element = elements[i];
                var local = element.LocalName;
                if (local.Contains('.', StringComparison.Ordinal)) continue;
                if (!IsWpf(element))
                {
                    if (element.Namespace is { } ns && !MarkupNamespaces.Contains(ns)) scan.Uses.Add(local);
                    continue;
                }
                if (AppKeysBuiltIns.HandlingControls.Contains(local) && !InResources(element))
                {
                    var control = new AppKeysControl(local, local == "ComboBox" && Markup.IsTrue(Markup.Property(element, "IsEditable")));
                    _controls.Add((element, control));
                    if (!scan.Controls.Contains(control)) scan.Controls.Add(control);
                }
                else if (Markup.Property(element, "KeyDown") is not null || Markup.Property(element, "PreviewKeyDown") is not null) scan.HandlesKeys = true;
            }
            for (var i = 0; i < elements.Count; i++)
            {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var element = elements[i];
                if (element.LocalName.Contains('.', StringComparison.Ordinal) || !IsWpf(element)) continue;
                switch (element.LocalName)
                {
                    case "KeyBinding":
                        KeyBinding(element);
                        break;
                    case "MouseBinding":
                        MouseBinding(element);
                        break;
                    case "CommandBinding":
                        CommandBinding(element);
                        break;
                    case "AccessText":
                        if (!_consumed.Contains(element)) StandaloneAccessText(element);
                        break;
                }
                if (KeyHolders.Contains(element.LocalName)) Holder(element);
            }
        }

        // ------------------------------------------------------------------ Bindings

        private void KeyBinding(Element element)
        {
            int key = 0;
            var modifiers = AppKeysModifiers.None;
            bool viaGesture = false, unreadable = false, bound = false, any = false;
            string written = "";
            foreach (var setting in Settings(element, "KeyBinding", "Key", "Modifiers", "Gesture"))
            {
                any = true;
                if (setting.Value is null || Markup.IsMarkup(setting.Value))
                {
                    bound = true;
                    continue;
                }
                var value = setting.Value.Trim();
                switch (setting.Name)
                {
                    case "Gesture":
                        written = value;
                        if (!TryParseKeyGesture(value, out var gesture, out var error))
                        {
                            unreadable = true;
                            Report(AppKeysRules.Unreadable, "Error", $"WPF cannot read the gesture \"{value}\": {error}. Loading this markup throws.",
                                "Write modifiers and a key joined with +, such as Ctrl+Shift+S, F5 or Alt+Left.", setting.Start, setting.Length, value);
                            continue;
                        }
                        (key, modifiers, viaGesture) = (gesture.Key, gesture.Modifiers, true);
                        if (!IsValid(key, modifiers))
                            Report(AppKeysRules.Refused, "Error", $"WPF refuses {gesture.Display}: {WhyInvalid(key, modifiers)}. Loading this markup throws NotSupportedException.",
                                Fix(key, modifiers), setting.Start, setting.Length, gesture.Display);
                        break;
                    case "Key":
                        written = value;
                        if (!TryParseKey(value, out var parsed, out var keyError))
                        {
                            unreadable = true;
                            Report(AppKeysRules.Unreadable, "Error", $"WPF cannot read Key=\"{value}\": {keyError}. Loading this markup throws.",
                                "Use a name of System.Windows.Input.Key, such as S, F5, Delete or OemPlus.", setting.Start, setting.Length, value);
                            continue;
                        }
                        (key, viaGesture) = (parsed, false);
                        break;
                    default:
                        if (!TryParseModifiers(value, out var read, out var modifierError))
                        {
                            unreadable = true;
                            Report(AppKeysRules.Unreadable, "Error", $"WPF cannot read Modifiers=\"{value}\": {modifierError}. Loading this markup throws.",
                                "Use Ctrl, Alt, Shift or Windows, joined with +.", setting.Start, setting.Length, value);
                            continue;
                        }
                        (modifiers, viaGesture) = (read, false);
                        break;
                }
            }
            AppKeysGesture? result = null;
            string display;
            if (unreadable) display = written;
            else if (bound) display = "set by a binding";
            else
            {
                result = new(key, modifiers);
                display = result.Display;
                if (key == 0)
                    Report(AppKeysRules.Unreadable, "Warning", any && written.Length > 0 ? $"\"{written}\" names no key, so this KeyBinding never fires." : "This KeyBinding has no key, so it never fires.",
                        written.EndsWith('+') ? "For the + key write OemPlus, as in Ctrl+OemPlus." : "Set Gesture, for example Gesture=\"Ctrl+S\".", element.NameStart, element.NameLength, written);
                else if (!viaGesture && !IsValid(key, modifiers))
                    Report(AppKeysRules.TypingKey, "Warning", IsLetterOrDigit(key)
                        ? $"{display} has no Ctrl, Alt or Windows, so it fires on plain typing in {ScopeText(Owner(element))}, also while a text box has focus. WPF lets it through only because Key and Modifiers are set one by one: as Gesture=\"{display}\" or in code it throws NotSupportedException."
                        : $"{display} fires as soon as the modifier key itself is pressed. WPF refuses it as a Gesture or in code ({WhyInvalid(key, modifiers)}).",
                        Fix(key, modifiers), element.NameStart, element.NameLength, display);
            }
            AddBinding(element, AppKeysKind.KeyBinding, result, display, Command(element, "KeyBinding"));
        }

        private void MouseBinding(Element element)
        {
            int action = 0;
            var modifiers = AppKeysModifiers.None;
            bool unreadable = false, bound = false;
            string written = "";
            foreach (var setting in Settings(element, "MouseBinding", "MouseAction", "Gesture"))
            {
                if (setting.Value is null || Markup.IsMarkup(setting.Value))
                {
                    bound = true;
                    continue;
                }
                var value = setting.Value.Trim();
                written = value;
                if (setting.Name == "Gesture")
                {
                    if (TryParseMouseGesture(value, out var gesture, out var error))
                    {
                        (action, modifiers) = (gesture.Key, gesture.Modifiers);
                        continue;
                    }
                    unreadable = true;
                    Report(AppKeysRules.Unreadable, "Error", $"WPF cannot read the mouse gesture \"{value}\": {error}. Loading this markup throws.",
                        "Write modifiers and a mouse action joined with +, such as Ctrl+LeftClick or LeftDoubleClick.", setting.Start, setting.Length, value);
                }
                else if (TryParseMouseAction(value, out var read, out var actionError)) action = read;
                else
                {
                    unreadable = true;
                    Report(AppKeysRules.Unreadable, "Error", $"WPF cannot read MouseAction=\"{value}\": {actionError}. Loading this markup throws.",
                        "Use LeftClick, RightClick, MiddleClick, WheelClick, LeftDoubleClick, RightDoubleClick or MiddleDoubleClick.", setting.Start, setting.Length, value);
                }
            }
            AppKeysGesture? result = unreadable || bound ? null : new(action, modifiers, IsMouse: true);
            AddBinding(element, AppKeysKind.MouseBinding, result, result?.Display ?? (unreadable ? written : "set by a binding"), Command(element, "MouseBinding"));
        }

        private void AddBinding(Element element, AppKeysKind kind, AppKeysGesture? gesture, string display, (string Display, string Id) command)
        {
            var owner = Owner(element);
            var (line, column) = _lines.At(element.NameStart);
            scan.Bindings.Add(new()
            {
                Kind = kind, Gesture = gesture, GestureText = display, Command = command.Display.Length == 0 ? "no command" : command.Display, CommandId = command.Id,
                Path = scan.Path, Line = line, Column = column, Start = element.NameStart, Length = element.NameLength, ElementPath = PathOf(element),
                RootKey = scan.Path, Root = scan.RootName, Scope = ScopeText(owner), Owner = owner is null ? 0 : OwnerId(owner),
                OwnerIsRoot = ReferenceEquals(owner, root), Inside = owner is null ? [] : ControlsInside(owner),
            });
        }

        private void CommandBinding(Element element)
        {
            var (display, id) = Command(element, "CommandBinding");
            if (id.Length == 0) return;
            var (line, column) = _lines.At(element.NameStart);
            scan.CommandBindings.Add(new(id, display, scan.Path, line, column, element.NameStart, element.NameLength));
        }

        /// <summary>The element whose InputBindings hold <paramref name="binding"/>; null when it is not in an InputBindings.</summary>
        private static Element? Owner(Element binding) =>
            binding.Parent is { } holder && holder.LocalName.EndsWith(".InputBindings", StringComparison.Ordinal) ? holder.Parent : null;

        private int OwnerId(Element owner)
        {
            if (!_owners.TryGetValue(owner, out var id)) _owners[owner] = id = _owners.Count + 1;
            return id;
        }

        private string ScopeText(Element? owner) =>
            owner is null ? $"{scan.RootName} (outside InputBindings)" : ReferenceEquals(owner, root) ? scan.RootName : $"{scan.RootName} › {Describe(owner)}";

        private static string Describe(Element element) => Markup.NameOf(element) is { } name ? $"{element.LocalName} {name}" : element.LocalName;

        private List<AppKeysControl> ControlsInside(Element owner)
        {
            var found = new List<AppKeysControl>();
            foreach (var (element, control) in _controls)
                if (IsInside(element, owner) && !found.Contains(control)) found.Add(control);
            return found;
        }

        private static bool IsInside(Element element, Element ancestor)
        {
            for (var parent = element.Parent; parent is not null; parent = parent.Parent)
                if (ReferenceEquals(parent, ancestor)) return true;
            return false;
        }

        // ------------------------------------------------------------------ Menu items and access keys

        private void Holder(Element element)
        {
            var kind = element.LocalName;
            var source = KeyText(element);
            var clean = source is null ? "" : Clean(source.Value.Text);
            var command = Command(element, kind);
            if (command.Display.Length == 0 && Markup.Property(element, "Click") is { } click && !Markup.IsMarkup(click.Value.Text))
                command = ("Click: " + click.Value.Text.Trim(), "");
            if (kind == "MenuItem") MenuItem(element, source, clean, command);
            if (source is not { } key || Markup.AccessKey(key.Text, out _) is not { } letter) return;
            var gesture = AccessKeyGesture(letter);
            var what = $"{Markup.Words(kind)} \"{clean}\"";
            if (kind == "Label") what += LabelTarget(element);
            else if (command.Display.Length > 0) what += " · " + command.Display;
            AddAccessKey(element, letter, gesture, what, key.Start, key.Attribute);
        }

        private void StandaloneAccessText(Element element)
        {
            KeySource? source = Markup.Property(element, "Text") is { } attribute
                ? Markup.IsMarkup(attribute.Value.Text) ? null : new KeySource(attribute.Value.Text, attribute.ValueStart, attribute)
                : Markup.InnerText(element, text) is { } inner ? new KeySource(inner, element.StartTagEnd, null) : null;
            if (source is not { } key || Markup.AccessKey(key.Text, out _) is not { } letter) return;
            var holder = element.Parent;
            while (holder is not null && !KeyHolders.Contains(holder.LocalName)) holder = holder.Parent;
            var what = $"access text \"{Clean(key.Text)}\"" + (holder is null ? "" : $" in {Markup.Words(holder.LocalName)}");
            AddAccessKey(element, letter, AccessKeyGesture(letter), what, key.Start, key.Attribute);
        }

        private void AddAccessKey(Element element, char letter, AppKeysGesture? gesture, string what, int start, XamlSyntax.Attribute? attribute)
        {
            var scope = KeyScope(element);
            var (line, column) = _lines.At(element.NameStart);
            var display = "Alt+" + letter.ToString();
            scan.Bindings.Add(new()
            {
                Kind = AppKeysKind.AccessKey, Gesture = gesture, GestureText = display, Command = what, Path = scan.Path, Line = line, Column = column,
                Start = element.NameStart, Length = element.NameLength, ElementPath = PathOf(element), RootKey = scan.Path, Root = scan.RootName,
                Scope = ReferenceEquals(scope, root) ? scan.RootName : $"{scan.RootName} › {ScopeName(scope)}",
            });
            if (gesture is null || Markup.IsResource(element) || Markup.InTemplate(element)) return;
            if (_accessKeys.TryGetValue((scope, gesture), out var first))
            {
                var firstLine = _lines.At(first.Element.NameStart).Line;
                var (spanStart, spanLength) = attribute is null ? (start, 1) : (attribute.NameStart, attribute.ValueEnd + 1 - attribute.NameStart);
                Report(AppKeysRules.DuplicateAccessKey, "Warning",
                    $"{display} is also the access key of the {first.Text} on line {firstLine.ToString(CultureInfo.InvariantCulture)}: pressing it moves between them instead of acting.",
                    "Pick another letter for one of them.", spanStart, spanLength, display);
            }
            else _accessKeys[(scope, gesture)] = (element, what);
        }

        private void MenuItem(Element element, KeySource? header, string clean, (string Display, string Id) command)
        {
            if (Markup.Property(element, "InputGestureText") is { } shown && !Markup.IsMarkup(shown.Value.Text) && shown.Value.Text.Trim().Length > 0)
            {
                var value = shown.Value.Text.Trim();
                var (line, column) = _lines.At(shown.NameStart);
                var name = clean.Length > 0 ? $"\"{clean}\"" : "menu item";
                scan.Bindings.Add(new()
                {
                    Kind = AppKeysKind.MenuText, Gesture = MenuGesture(value), GestureText = value,
                    Command = command.Display.Length == 0 ? $"{name} · no command" : $"{name} · {command.Display}", CommandId = command.Id, Header = name,
                    Path = scan.Path, Line = line, Column = column, Start = shown.NameStart, Length = shown.ValueEnd + 1 - shown.NameStart, ElementPath = PathOf(element),
                    RootKey = scan.Path, Root = scan.RootName, Scope = $"{scan.RootName} › {ScopeName(KeyScope(element))}",
                });
            }
            var parent = Parent(element);
            if (parent?.LocalName != "Menu" || header is not { } source || clean.Length == 0 || Markup.AccessKey(source.Text, out _) is not null) return;
            var (start, length) = source.Attribute is { } attribute ? (attribute.NameStart, attribute.ValueEnd + 1 - attribute.NameStart) : (element.NameStart, element.NameLength);
            Report(AppKeysRules.NoMenuAccessKey, "Info", $"The menu \"{clean}\" has no access key, so it cannot be opened with Alt and a letter.",
                $"Put _ before the letter to press with Alt, as in \"_{clean}\".", start, length);
        }

        private string LabelTarget(Element label)
        {
            if (Markup.Property(label, "Target") is not { } target) return " · no Target, so the key does nothing";
            var value = target.Value.Text.Trim();
            var name = ParseExtension(value) is { } extension ? (extension.Argument("ElementName") ?? extension.Positional)?.Value.Trim() : null;
            return $" · focuses {(string.IsNullOrEmpty(name) ? value : name)}";
        }

        /// <summary>The literal text of a control's header or content, where its access key is written; null when it is bound or absent.</summary>
        private KeySource? KeyText(Element element)
        {
            var attribute = Markup.Property(element, Headered.Contains(element.LocalName) ? "Header" : "Content");
            if (attribute is not null)
                return Markup.IsMarkup(attribute.Value.Text) ? null : new KeySource(attribute.Value.Text, attribute.ValueStart, attribute);
            var content = element.Children.Where(child => !child.LocalName.Contains('.', StringComparison.Ordinal)).ToList();
            if (content.Count == 1 && content[0].LocalName == "AccessText" && IsWpf(content[0]))
            {
                var access = content[0];
                _consumed.Add(access);
                if (Markup.Property(access, "Text") is { } accessText)
                    return Markup.IsMarkup(accessText.Value.Text) ? null : new KeySource(accessText.Value.Text, accessText.ValueStart, accessText);
                return Markup.InnerText(access, text) is { } inner ? new KeySource(inner, access.StartTagEnd, null) : null;
            }
            return content.Count == 0 && Markup.InnerText(element, text) is { } own ? new KeySource(own, element.StartTagEnd, null) : null;
        }

        /// <summary>
        /// The scope an access key acts in: a menu item's menu level; for anything else the nearest window, user control, page, popup,
        /// tab, tool tip or menu, as WPF's access key manager scopes them.
        /// </summary>
        private Element KeyScope(Element element)
        {
            if (element.LocalName == "MenuItem") return Parent(element) ?? root;
            for (var parent = Parent(element); parent is not null; parent = Parent(parent))
                if (KeyScopes.Contains(parent.LocalName)) return parent;
            return root;
        }

        private string ScopeName(Element scope)
        {
            if (ReferenceEquals(scope, root)) return scan.RootName;
            return scope.LocalName switch
            {
                "Menu" => "main menu",
                "ContextMenu" => "context menu",
                "MenuItem" => $"menu \"{(KeyText(scope) is { } header ? Clean(header.Text) : "")}\"",
                _ => Describe(scope),
            };
        }

        /// <summary>The parent element, skipping property elements such as <c>Menu.Items</c>.</summary>
        private static Element? Parent(Element element)
        {
            var parent = element.Parent;
            while (parent is not null && parent.LocalName.Contains('.', StringComparison.Ordinal)) parent = parent.Parent;
            return parent;
        }

        // ------------------------------------------------------------------ Shared reading

        private readonly record struct Setting(string Name, string? Value, int Start, int Length);

        /// <summary>
        /// The values of the named properties in the order WPF sets them: attributes as written, then property elements such as
        /// <c>&lt;KeyBinding.Key&gt;A&lt;/KeyBinding.Key&gt;</c>. A property element that holds markup has a null value.
        /// </summary>
        private IEnumerable<Setting> Settings(Element element, string owner, params string[] names)
        {
            foreach (var attribute in element.Attributes)
            {
                var (prefix, local) = SplitName(attribute.Name);
                if (prefix.Length == 0 && Array.IndexOf(names, local) >= 0)
                    yield return new(local, attribute.Value.Text, attribute.NameStart, attribute.ValueEnd + 1 - attribute.NameStart);
            }
            foreach (var child in element.Children)
            {
                var local = child.LocalName;
                var dot = local.IndexOf('.', StringComparison.Ordinal);
                if (dot < 0 || local[..dot] != owner || Array.IndexOf(names, local[(dot + 1)..]) < 0) continue;
                yield return new(local[(dot + 1)..], child.Children.Count > 0 ? null : Markup.InnerText(child, text) ?? "", child.NameStart, child.NameLength);
            }
        }

        /// <summary>The command an element runs, as shown and as compared: <c>{Binding SaveCommand}</c> is "SaveCommand" and "Binding:SaveCommand".</summary>
        private (string Display, string Id) Command(Element element, string owner)
        {
            if (Markup.Property(element, "Command") is { } attribute) return ReadCommand(element, attribute.Value.Text);
            var property = element.Children.FirstOrDefault(child => child.LocalName == owner + ".Command");
            if (property is null) return ("", "");
            if (property.Children.FirstOrDefault(child => child.LocalName == "Binding") is { } binding)
            {
                var path = (binding.Attribute("Path")?.Value.Text ?? "").Trim();
                return (path.Length == 0 ? "{Binding}" : path, "Binding:" + path);
            }
            if (property.Children.FirstOrDefault(child => child.LocalName == "Static" && child.Namespace == Language) is { } member)
                return Named(element, (member.Attribute("Member")?.Value.Text ?? "").Trim());
            return Markup.InnerText(property, text) is { } inner ? ReadCommand(element, inner) : ("set in markup", "");
        }

        private static (string Display, string Id) ReadCommand(Element element, string value)
        {
            var trimmed = value.Trim();
            if (!Markup.IsMarkup(trimmed)) return Named(element, trimmed);
            if (ParseExtension(trimmed) is not { } extension) return (trimmed, "");
            var local = SplitName(extension.Name).Local;
            if (local == "Binding")
            {
                var path = (extension.Argument("Path") ?? extension.Positional)?.Value.Trim() ?? "";
                return (path.Length == 0 ? "{Binding}" : path, "Binding:" + path);
            }
            if (IsExtension(element, extension, Language, "Static")) return Named(element, (extension.Argument("Member") ?? extension.Positional)?.Value.Trim() ?? "");
            if (local is "StaticResource" or "DynamicResource")
            {
                var key = (extension.Positional ?? extension.Argument("ResourceKey"))?.Value.Trim() ?? "";
                return ($"resource {key}", "Resource:" + key);
            }
            return (trimmed, "");
        }

        /// <summary>A command written by name: a built-in one, with or without its owner, or a static member such as <c>local:AppCommands.Save</c>.</summary>
        private static (string Display, string Id) Named(Element element, string member)
        {
            if (member.Length == 0) return ("", "");
            var (prefix, local) = SplitName(member);
            if ((prefix.Length == 0 || element.LookupNamespace(prefix) == Presentation) && AppKeysBuiltIns.Resolve(local) is { } builtIn) return (builtIn, builtIn);
            return (local, local);
        }

        private void Report(string id, string severity, string message, string hint, int start, int length, string gesture = "")
        {
            var (line, column) = _lines.At(start);
            scan.Findings.Add(new(id, severity, message, hint, scan.Path, line, column, start, Math.Max(1, length)) { RootKey = scan.Path, GestureText = gesture });
        }

        private static bool IsWpf(Element element)
        {
            var (prefix, _) = SplitName(element.Name);
            var ns = element.LookupNamespace(prefix);
            return ns == Presentation || ns is null && prefix.Length == 0;
        }

        private static bool InResources(Element element)
        {
            for (var parent = element.Parent; parent is not null; parent = parent.Parent)
                if (parent.LocalName.EndsWith(".Resources", StringComparison.Ordinal) || parent.LocalName == "ResourceDictionary") return true;
            return false;
        }
    }

    /// <summary>Where an access key is written: the text, where it starts, and its attribute when it is one.</summary>
    private readonly record struct KeySource(string Text, int Start, XamlSyntax.Attribute? Attribute);

    /// <summary>A header as people read it: access key marks taken out, a doubled underscore kept as one.</summary>
    internal static string Clean(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '_' && i + 1 < text.Length && text[i + 1] == '_')
            {
                builder.Append('_');
                i++;
                continue;
            }
            if (text[i] != '_') builder.Append(text[i]);
        }
        return builder.ToString().Trim();
    }

    /// <summary>How to make a refused gesture acceptable.</summary>
    internal static string Fix(int key, AppKeysModifiers modifiers) => IsLetterOrDigit(key)
        ? $"Add Ctrl or Alt, as in {new AppKeysGesture(key, modifiers | AppKeysModifiers.Control).Display}, or use a function key."
        : "Use a key other than Ctrl, Alt or Windows with these modifiers.";

    /// <summary>"Window/Grid/ListBox#Orders/ListBox.InputBindings/KeyBinding[2]": names where they exist, positions among equal siblings.</summary>
    internal static string PathOf(Element element)
    {
        var parts = new List<string>();
        for (var current = element; current is not null; current = current.Parent)
        {
            var label = current.LocalName;
            if (Markup.NameOf(current) is { } name) label += "#" + name;
            else if (current.Parent is { } parent)
            {
                int same = 0, index = 0;
                foreach (var sibling in parent.Children)
                    if (sibling.Name == current.Name)
                    {
                        same++;
                        if (ReferenceEquals(sibling, current)) index = same;
                    }
                if (same > 1) label += $"[{index.ToString(CultureInfo.InvariantCulture)}]";
            }
            parts.Add(label);
        }
        parts.Reverse();
        return string.Join('/', parts);
    }
}
