using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Diagnostics;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Inspection.UiTestRecord;

namespace WpfStudio.Inspection.Agent;

internal sealed partial class RunningInspector
{
    /// <summary>
    /// Class handlers that turn what the user does into steps. They are registered once for the process, the first time a recording
    /// starts, and do nothing while none runs. They only observe: they never mark an event handled, never wait, and catch everything,
    /// so a failure here cannot change what the application does.
    /// </summary>
    private static class UiTestHooks
    {
        /// <summary>A change counts as the user's when input came this recently on the element's thread.</summary>
        private const long InputWindowMilliseconds = 1500;
        private static int _registered;
        private static UiTestRecording? _active;

        // Per UI thread: the last input and what it went to, the mouse-down a click needs, and the last key that became a step.
        [ThreadStatic]
        private static long t_lastInput;

        [ThreadStatic]
        private static WeakReference<DependencyObject>? t_lastTarget;

        [ThreadStatic]
        private static WeakReference<RoutedEventArgs>? t_lastArgs;

        [ThreadStatic]
        private static WeakReference<DependencyObject>? t_pressed;

        [ThreadStatic]
        private static long t_keyStep;

        public static void Start(UiTestRecording recording)
        {
            Register();
            Volatile.Write(ref _active, recording);
        }

        public static void Stop(UiTestRecording recording) => Interlocked.CompareExchange(ref _active, null, recording);

        private static UiTestRecording? Active => Volatile.Read(ref _active);

        private static void Register()
        {
            if (Interlocked.Exchange(ref _registered, 1) != 0) return;
            // EventManager takes its own lock, so this runs on the agent's thread. handledEventsToo: the application marking an event
            // handled, as a button does with its click, must not hide it.
            EventManager.RegisterClassHandler(typeof(UIElement), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPreviewMouseDown), true);
            EventManager.RegisterClassHandler(typeof(UIElement), UIElement.PreviewMouseUpEvent, new MouseButtonEventHandler(OnPreviewMouseUp), true);
            EventManager.RegisterClassHandler(typeof(UIElement), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown), true);
            EventManager.RegisterClassHandler(typeof(UIElement), UIElement.PreviewTextInputEvent, new TextCompositionEventHandler(OnPreviewTextInput), true);
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler(OnClick), true);
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, new RoutedEventHandler(OnClick), true);
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent, new RoutedEventHandler(OnSubmenuOpened), true);
            EventManager.RegisterClassHandler(typeof(Hyperlink), Hyperlink.ClickEvent, new RoutedEventHandler(OnClick), true);
            EventManager.RegisterClassHandler(typeof(TextBox), TextBoxBase.TextChangedEvent, new TextChangedEventHandler(OnTextChanged), true);
            EventManager.RegisterClassHandler(typeof(PasswordBox), PasswordBox.PasswordChangedEvent, new RoutedEventHandler(OnPasswordChanged), true);
            EventManager.RegisterClassHandler(typeof(TextBox), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnLostKeyboardFocus), true);
            EventManager.RegisterClassHandler(typeof(PasswordBox), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnLostKeyboardFocus), true);
            EventManager.RegisterClassHandler(typeof(Selector), Selector.SelectionChangedEvent, new SelectionChangedEventHandler(OnSelectionChanged), true);
            EventManager.RegisterClassHandler(typeof(ToggleButton), ToggleButton.CheckedEvent, new RoutedEventHandler(OnChecked), true);
            EventManager.RegisterClassHandler(typeof(ToggleButton), ToggleButton.UncheckedEvent, new RoutedEventHandler(OnUnchecked), true);
            EventManager.RegisterClassHandler(typeof(ToggleButton), ToggleButton.IndeterminateEvent, new RoutedEventHandler(OnIndeterminate), true);
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded), true);
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.UnloadedEvent, new RoutedEventHandler(OnUnloaded), true);
        }

        /// <summary>
        /// A tunnelling input event reaches every element on its route with the same arguments; only the first, at the top of the
        /// route, is used.
        /// </summary>
        private static bool First(RoutedEventArgs e)
        {
            if (t_lastArgs is null) t_lastArgs = new(e);
            else if (t_lastArgs.TryGetTarget(out var seen) && ReferenceEquals(seen, e)) return false;
            else t_lastArgs.SetTarget(e);
            return true;
        }

        private static void MarkInput(object? target)
        {
            t_lastInput = Environment.TickCount64;
            if (target is not DependencyObject element) return;
            if (t_lastTarget is null) t_lastTarget = new(element);
            else t_lastTarget.SetTarget(element);
        }

        private static bool RecentInput() => t_lastInput != 0 && Environment.TickCount64 - t_lastInput <= InputWindowMilliseconds;

        /// <summary>The change came from the user: the element has the focus or the mouse, or the last input went to it or inside it.</summary>
        private static bool UserCaused(UIElement element)
        {
            if (!RecentInput()) return false;
            if (element.IsKeyboardFocusWithin || element.IsMouseOver) return true;
            if (t_lastTarget?.TryGetTarget(out var target) != true) return false;
            for (int i = 0; target is not null && i < 128; i++, target = UiParent(target))
                if (ReferenceEquals(target, element)) return true;
            return false;
        }

        /// <summary>A key that became a step also clicks a default button or an access key's target; that click is the key's doing.</summary>
        private static bool CausedByKeyStep() =>
            t_keyStep != 0 && Environment.TickCount64 - t_keyStep <= 250 && InputManager.Current.MostRecentInputDevice is KeyboardDevice;

        private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (Active is null || !First(e)) return;
                MarkInput(e.OriginalSource);
                var pressed = e.ChangedButton == MouseButton.Left ? ClickTarget(e.OriginalSource as DependencyObject) : null;
                if (pressed is null) t_pressed = null;
                else if (t_pressed is null) t_pressed = new(pressed);
                else t_pressed.SetTarget(pressed);
            }
            catch (Exception) { }
        }

        /// <summary>A click on an element that no other handler records, such as a named image or text: down and up on the same one.</summary>
        private static void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (Active is not { } recording || !First(e)) return;
                MarkInput(e.OriginalSource);
                if (e.ChangedButton != MouseButton.Left || t_pressed?.TryGetTarget(out var pressed) != true) return;
                t_pressed = null;
                if (ClickTarget(e.OriginalSource as DependencyObject) is { } target && ReferenceEquals(target, pressed))
                    recording.Add(Step(UiTestRecordKinds.Click, target));
            }
            catch (Exception) { }
        }

        private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            try
            {
                if (Active is not null && First(e)) MarkInput(Keyboard.FocusedElement ?? e.OriginalSource);
            }
            catch (Exception) { }
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (Active is not { } recording || !First(e)) return;
                var focused = Keyboard.FocusedElement as DependencyObject;
                MarkInput(focused ?? e.OriginalSource);
                if (e.IsRepeat || Gesture(e, focused) is not { } gesture) return;
                t_keyStep = Environment.TickCount64;
                recording.Add(focused is null or Window
                    ? Unlocated(UiTestRecordKinds.Key, focused as Window ?? Window.GetWindow(e.OriginalSource as DependencyObject ?? (DependencyObject)sender)) with { Value = gesture }
                    : Step(UiTestRecordKinds.Key, Field(focused), gesture));
            }
            catch (Exception) { }
        }

        private static void OnSubmenuOpened(object sender, RoutedEventArgs e) => OnClick(sender, e);

        private static void OnClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Active is not { } recording || !ReferenceEquals(sender, e.OriginalSource) || sender is not DependencyObject element) return;
                // Check boxes are recorded as checked or unchecked; a control's own parts, such as a scroll bar's arrows, are not steps.
                if (element is ToggleButton || IsTemplatePart(element) || CausedByKeyStep()) return;
                if (element is MenuItem { HasItems: true } && e.RoutedEvent == MenuItem.ClickEvent) return;
                bool user = element is UIElement ui ? UserCaused(ui) : RecentInput();
                if (user) recording.Add(Step(UiTestRecordKinds.Click, element));
            }
            catch (Exception) { }
        }

        private static void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            try
            {
                if (Active is not { } recording || sender is not TextBox box || !ReferenceEquals(sender, e.OriginalSource)) return;
                if (box.IsReadOnly || !box.IsKeyboardFocusWithin || !RecentInput()) return;
                var field = Field(box);
                recording.Typed(field, Step(UiTestRecordKinds.Type, field));
            }
            catch (Exception) { }
        }

        private static void OnPasswordChanged(object sender, RoutedEventArgs e)
        {
            try
            {
                // The password itself is never read: the step only says which box it went into.
                if (Active is not { } recording || sender is not PasswordBox box || !ReferenceEquals(sender, e.OriginalSource)) return;
                if (!box.IsKeyboardFocusWithin || !RecentInput()) return;
                recording.Typed(box, Step(UiTestRecordKinds.Secret, box));
            }
            catch (Exception) { }
        }

        private static void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            try
            {
                if (Active is { } recording && ReferenceEquals(sender, e.OriginalSource) && sender is DependencyObject field)
                    recording.FocusLeft(Field(field));
            }
            catch (Exception) { }
        }

        private static void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                // Selection events bubble: a combo box inside a list item raises them on the list too.
                if (Active is not { } recording || sender is not Selector selector || !ReferenceEquals(sender, e.OriginalSource)) return;
                if (e.AddedItems.Count == 0 || selector.SelectedIndex < 0 || IsTemplatePart(selector) || CausedByKeyStep() || !UserCaused(selector)) return;
                var (text, byText) = ItemText(selector, selector.SelectedItem);
                recording.Add(Step(UiTestRecordKinds.Select, selector, text, selector.SelectedIndex, byText));
            }
            catch (Exception) { }
        }

        private static void OnChecked(object sender, RoutedEventArgs e) => OnToggled(sender, e);
        private static void OnUnchecked(object sender, RoutedEventArgs e) => OnToggled(sender, e);
        private static void OnIndeterminate(object sender, RoutedEventArgs e) => OnToggled(sender, e);

        private static void OnToggled(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Active is not { } recording || sender is not ToggleButton toggle || !ReferenceEquals(sender, e.OriginalSource)) return;
                // Checking a radio button unchecks the others in its group; only the one the user chose is a step.
                if (toggle is RadioButton && e.RoutedEvent != ToggleButton.CheckedEvent) return;
                if (IsTemplatePart(toggle) || CausedByKeyStep() || !UserCaused(toggle)) return;
                recording.Add(Step(UiTestRecordKinds.Toggle, toggle, toggle.IsChecked switch { true => "true", false => "false", null => null }));
            }
            catch (Exception) { }
        }

        private static void OnLoaded(object sender, RoutedEventArgs e) => OnWindow(sender, e, UiTestRecordKinds.WindowOpened);
        private static void OnUnloaded(object sender, RoutedEventArgs e) => OnWindow(sender, e, UiTestRecordKinds.WindowClosed);

        private static void OnWindow(object sender, RoutedEventArgs e, string kind)
        {
            try
            {
                if (Active is { } recording && sender is Window window && ReferenceEquals(sender, e.OriginalSource))
                    recording.Add(Unlocated(kind, window));
            }
            catch (Exception) { }
        }

        /// <summary>The control that takes the text: a combo box or date picker for the text box inside it, otherwise the element.</summary>
        private static DependencyObject Field(DependencyObject element) =>
            element is FrameworkElement { TemplatedParent: Control control } && element is TextBoxBase ? control : element;

        /// <summary>An element a control's template made, such as a combo box's drop-down button. A data template's elements are not parts.</summary>
        private static bool IsTemplatePart(DependencyObject element) =>
            element is FrameworkElement { TemplatedParent: Control } or FrameworkContentElement { TemplatedParent: Control };

        /// <summary>
        /// For a click no other handler records: the nearest element up from where the mouse went that a test can find by its own
        /// AutomationId or x:Name and that is not a layout container. Controls that other handlers record end the search.
        /// </summary>
        private static FrameworkElement? ClickTarget(DependencyObject? origin)
        {
            var current = origin;
            for (int i = 0; current is not null && i < 12; i++, current = UiParent(current))
            {
                if (current is ButtonBase or MenuItem or Hyperlink or TextBoxBase or PasswordBox or Selector or Thumb or ScrollBar or Window or Page or UserControl
                    || ItemsControl.ItemsControlFromItemContainer(current) is Selector) return null;
                if (current is not FrameworkElement element || IsTemplatePart(element)) continue;
                if (element is Panel or Decorator or ScrollViewer or ContentPresenter or ItemsPresenter or AdornerDecorator) continue;
                if (!string.IsNullOrEmpty(AutomationProperties.GetAutomationId(element)) || !string.IsNullOrEmpty(element.Name)) return element;
            }
            return null;
        }

        private static DependencyObject? UiParent(DependencyObject current) =>
            current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);

        /// <summary>
        /// A shortcut worth replaying: one with Ctrl or Alt, a function key, Enter or Escape. Editing keys inside a text field, and
        /// Enter in a field that takes new lines, are typing rather than steps.
        /// </summary>
        private static string? Gesture(KeyEventArgs e, DependencyObject? focused)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin
                or Key.ImeProcessed or Key.DeadCharProcessed or Key.CapsLock or Key.NumLock or Key.Scroll or Key.System) return null;
            var modifiers = Keyboard.Modifiers;
            if ((modifiers & ModifierKeys.Windows) != 0) return null;
            bool control = (modifiers & ModifierKeys.Control) != 0, alt = (modifiers & ModifierKeys.Alt) != 0;
            bool function = key is >= Key.F1 and <= Key.F24;
            if (!control && !alt && !function && key is not (Key.Enter or Key.Escape)) return null;
            if (focused is TextBoxBase or PasswordBox)
            {
                if (control && !alt && key is Key.A or Key.C or Key.V or Key.X or Key.Z or Key.Y or Key.Left or Key.Right or Key.Up or Key.Down
                    or Key.Home or Key.End or Key.Back or Key.Delete or Key.Insert) return null;
                if (key == Key.Enter && !control && !alt && focused is TextBox { AcceptsReturn: true }) return null;
            }
            return (control ? "Ctrl+" : "") + (alt ? "Alt+" : "") + ((modifiers & ModifierKeys.Shift) != 0 ? "Shift+" : "") + KeyName(key);
        }

        /// <summary>The key as the test generator names it: A, 0, F5, Enter, PageDown, Plus.</summary>
        private static string KeyName(Key key) => key switch
        {
            >= Key.A and <= Key.Z => key.ToString(),
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
            >= Key.F1 and <= Key.F24 => key.ToString(),
            Key.Enter => "Enter",
            Key.Escape => "Escape",
            Key.Tab => "Tab",
            Key.Delete => "Delete",
            Key.Back => "Backspace",
            Key.Space => "Space",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Left => "Left",
            Key.Up => "Up",
            Key.Right => "Right",
            Key.Down => "Down",
            Key.Insert => "Insert",
            Key.OemPlus or Key.Add => "Plus",
            Key.OemMinus or Key.Subtract => "Minus",
            Key.OemComma => "Comma",
            Key.OemPeriod or Key.Decimal => "Period",
            _ => key.ToString(),
        };

        /// <summary>A step on an element: how a test finds it, its window, and where it is written, when WPF knows.</summary>
        public static UiTestRecordStep Step(string kind, DependencyObject element, string? value = null, int? index = null, bool itemByText = false)
        {
            var peer = PeerOf(element);
            string controlType = "Custom";
            string? visible = null;
            if (peer is not null)
            {
                controlType = peer.GetAutomationControlType().ToString();
                // A password box's name is never its text, but nothing about it is read beyond what identifies it.
                visible = element is PasswordBox ? null : peer.GetName();
            }
            var window = Window.GetWindow(element);
            var facts = new UiTestRecordElementFacts(controlType, AutomationProperties.GetAutomationId(element),
                element is FrameworkElement framework ? framework.Name : element is FrameworkContentElement content ? content.Name : null,
                AutomationProperties.GetName(element), visible, element is FrameworkElement { TemplatedParent: not null } or FrameworkContentElement { TemplatedParent: not null });
            var locator = UiTestRecordLocatorChooser.Choose(facts, () => PathTo(element, window));
            return new(0, kind, locator, TypeName(element.GetType()), value is null ? null : Limit(value, UiTestRecordProtocol.MaximumTextLength), index, itemByText,
                Window: WindowOf(window), Source: SourceOf(element), Time: DateTimeOffset.UtcNow);
        }

        /// <summary>A step no element locates, such as a window opening or a key pressed with nothing focused.</summary>
        private static UiTestRecordStep Unlocated(string kind, Window? window) =>
            new(0, kind, new(UiTestRecordLocatorKinds.None, UiTestRecordStrengths.Weak), window is null ? null : TypeName(window.GetType()),
                Window: WindowOf(window), Time: DateTimeOffset.UtcNow);

        private static AutomationPeer? PeerOf(DependencyObject element) => element switch
        {
            UIElement ui => UIElementAutomationPeer.CreatePeerForElement(ui),
            ContentElement content => ContentElementAutomationPeer.CreatePeerForElement(content),
            _ => null,
        };

        private static UiTestRecordWindow? WindowOf(Window? window) => window is null ? null
            : new(UiTestRecordLocatorChooser.Usable(window.Title),
                UiTestRecordLocatorChooser.Usable(AutomationProperties.GetAutomationId(window)) ?? UiTestRecordLocatorChooser.Usable(window.Name));

        private static InspectionSourceHint? SourceOf(DependencyObject element)
        {
            try
            {
                var info = VisualDiagnostics.GetXamlSourceInfo(element);
                if (info?.SourceUri is not null && info.LineNumber > 0 && info.LinePosition > 0 && info.SourceUri.ToString() is { Length: <= 2048 } uri)
                    return new(uri, info.LineNumber, info.LinePosition);
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// What a test reads as the element's text, in the order the generated test reads it: UI Automation's value (a text box's or
        /// combo box's text), a list's selected item, then the name. A password box has none.
        /// </summary>
        public static string? TextOf(DependencyObject element)
        {
            if (element is PasswordBox) return null;
            if (element is TextBox box) return box.Text;
            if (element is ComboBox combo) return combo.Text;
            var peer = PeerOf(element);
            if (ValueOf(peer) is { } value) return Limit(value, UiTestRecordProtocol.MaximumTextLength);
            if (element is Selector selector)
                // A data item's name is its ToString, which is never called here: the text is unknown.
                return selector.SelectedItem is null ? "" : ItemText(selector, selector.SelectedItem) is { ByText: true, Text: { } text } ? text : null;
            return peer?.GetName() is { } name ? Limit(name, UiTestRecordProtocol.MaximumTextLength) : null;
        }

        /// <summary>
        /// The selected item's text and whether it is what UI Automation names the item, so a test can select it by text. A data
        /// object is named by its ToString, which is never called here: the step keeps the text its row shows and its index.
        /// </summary>
        private static (string? Text, bool ByText) ItemText(Selector selector, object? item)
        {
            string? text = item switch
            {
                null => null,
                string s => s,
                Enum or bool or char or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal =>
                    Convert.ToString(item, CultureInfo.CurrentCulture),
                HeaderedContentControl { Header: string header } => header,
                HeaderedItemsControl { Header: string header } => header,
                ContentControl { Content: string content } => content,
                _ => null,
            };
            if (UiTestRecordLocatorChooser.Usable(text) is { } named) return (named, true);
            return (selector.ItemContainerGenerator.ContainerFromItem(item) is DependencyObject container ? FirstText(container) : null, false);
        }

        /// <summary>The first text a container shows, such as a row's first cell, looking at no more than 64 elements.</summary>
        private static string? FirstText(DependencyObject container)
        {
            var queue = new Queue<DependencyObject>();
            queue.Enqueue(container);
            for (int seen = 0; queue.Count > 0 && seen < 64; seen++)
            {
                var current = queue.Dequeue();
                if (current is TextBlock { Text: { Length: > 0 } text } && UiTestRecordLocatorChooser.Usable(text) is { } usable) return usable;
                if (current is not (Visual or Visual3D)) continue;
                int count = Math.Min(VisualTreeHelper.GetChildrenCount(current), 16);
                for (int i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(current, i));
            }
            return null;
        }

        /// <summary>
        /// The element's position as UI Automation's control view shows it: for each level from the window down, its control type and
        /// its index among the children of that type. Read only when nothing better finds the element, and given up past a few hundred
        /// automation elements or for an element outside a window, such as one in a popup.
        /// </summary>
        private static IReadOnlyList<UiTestRecordPathPart>? PathTo(DependencyObject element, Window? window)
        {
            try
            {
                if (window is null || element is not UIElement target) return null;
                var chain = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
                for (DependencyObject? current = target; current is not null && chain.Count < 256; current = UiParent(current))
                {
                    chain.Add(current);
                    if (ReferenceEquals(current, window)) break;
                }
                if (!chain.Contains(window) || UIElementAutomationPeer.CreatePeerForElement(window) is not { } peer) return null;
                var parts = new List<UiTestRecordPathPart>();
                int budget = 600;
                while (parts.Count < UiTestRecordProtocol.MaximumPathLength)
                {
                    var children = new List<AutomationPeer>();
                    ControlChildren(peer, children, 0, ref budget);
                    int position = children.FindIndex(child => OwnerOf(child) is { } owner && chain.Contains(owner));
                    if (position < 0) return null;
                    var next = children[position];
                    var type = next.GetAutomationControlType();
                    parts.Add(new(type.ToString(), children.Take(position).Count(child => child.GetAutomationControlType() == type)));
                    if (ReferenceEquals(OwnerOf(next), target)) return parts;
                    peer = next;
                }
                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>A peer's children in the control view: elements that are not controls are skipped and their children taken instead.</summary>
        private static void ControlChildren(AutomationPeer peer, List<AutomationPeer> children, int depth, ref int budget)
        {
            if (peer.GetChildren() is not { } all) return;
            foreach (var child in all)
            {
                if (--budget < 0) return;
                if (child.IsControlElement()) children.Add(child);
                else if (depth < 8) ControlChildren(child, children, depth + 1, ref budget);
            }
        }

        private static DependencyObject? OwnerOf(AutomationPeer peer) => peer switch
        {
            UIElementAutomationPeer element => element.Owner,
            ContentElementAutomationPeer content => content.Owner,
            ItemAutomationPeer item when item.ItemsControlAutomationPeer?.Owner is ItemsControl items => items.ItemContainerGenerator.ContainerFromItem(item.Item),
            _ => null,
        };
    }
}
