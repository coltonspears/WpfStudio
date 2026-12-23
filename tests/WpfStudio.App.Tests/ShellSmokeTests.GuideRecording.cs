using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Showcase;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Tests;

/// <summary>
/// Records the user guide's scenes in the real shell instead of checking it, when WPFSTUDIO_GUIDE_RECORD names them
/// (comma-separated, or "all"). Each scene drives the shell as a reader would and keeps a frame of the window, open
/// pop-ups included, after every step, with where the pointer is, what it clicks and what the step says.
/// tools/guide-film/recorded.py turns the frames into narrated video; tools/guide-film/README.md says how to run both.
/// </summary>
public sealed partial class ShellSmokeTests
{
    private async Task RecordGuideAsync(string root, string data, MainWindow window, ShellViewModel shell, TestDialogs dialogs, string names)
    {
        window.Width = GuideRecorder.Width;
        window.Height = GuideRecorder.Height;
        await Idle();
        var folder = Environment.GetEnvironmentVariable("WPFSTUDIO_GUIDE_OUTPUT") is { Length: > 0 } chosen ? chosen : Path.Combine(root, "tools", "guide-film", "sources", "recordings");
        // "all" means the guide's scenes; probe only checks the recorder itself.
        var wanted = names.Trim() == "all" ? GuideScenes.Keys.Where(name => name != "probe").ToArray() : names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // The scenes open the practice files from a neutral folder, so no path of this computer appears on screen.
        // WPFSTUDIO_GUIDE_PRACTICE names another, for two recordings at once; the published ones use the default.
        var practice = Environment.GetEnvironmentVariable("WPFSTUDIO_GUIDE_PRACTICE") is { Length: > 0 } elsewhere
            ? elsewhere
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "Order desk");
        var claim = ClaimPracticeFolder(practice);
        var examples = Path.Combine(root, "docs", "guide", "examples");
        foreach (var file in Directory.EnumerateFiles(examples, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(examples, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")) continue;
            var target = Path.Combine(practice, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        var stage = new GuideStage(root, data, window, shell, dialogs, practice);
        try
        {
            using var hover = GuideNoHover(stage);
            foreach (var name in wanted)
            {
                if (!GuideScenes.TryGetValue(name, out var scene)) throw new ArgumentException($"No guide scene is called {name}. Known: {string.Join(", ", GuideScenes.Keys)}.");
                var clock = Stopwatch.StartNew();
                var recorder = new GuideRecorder(window, Path.Combine(folder, name));
                await scene(stage, recorder);
                recorder.Save(name);
                output.WriteLine($"Recorded {name}: {recorder.Shots} steps, {recorder.Frames} frames in {clock.Elapsed.TotalSeconds:N0} s.");
            }
        }
        finally
        {
            try
            {
                Directory.Delete(practice, recursive: true);
                // Only once the folder is gone: a copy left behind, say while a file in it is still open, stays claimed.
                File.Delete(claim);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Makes the practice folder, or takes back one an earlier recording made and could not remove, and returns the file
    /// that records the claim. The recording removes the folder when it ends, so a folder the recorder did not make is
    /// refused rather than emptied. The claim is kept in the temp folder, not in the practice folder, where the scenes
    /// would show it.
    /// </summary>
    private static string ClaimPracticeFolder(string practice)
    {
        var full = Path.GetFullPath(practice);
        var key = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(full.ToUpperInvariant())))[..16];
        var claim = Path.Combine(Path.GetTempPath(), $"wpfstudio-guide-practice-{key}.txt");
        if (Directory.Exists(full) && !File.Exists(claim))
        {
            throw new InvalidOperationException(
                $"The practice folder {full} already exists, and no guide recording made it. A recording removes its practice folder when it ends, "
                + "so move that folder away, or set WPFSTUDIO_GUIDE_PRACTICE to a folder that does not exist yet.");
        }
        File.WriteAllText(claim, full);
        Directory.CreateDirectory(full);
        return claim;
    }

    /// <summary>What a scene works with; <paramref name="Practice"/> holds a copy of docs/guide/examples, the OrderDesk WPF project included, without build output.</summary>
    private sealed record GuideStage(string Root, string Data, MainWindow Window, ShellViewModel Shell, TestDialogs Dialogs, string Practice);

    /// <summary>
    /// Keeps the frames and timeline of one scene. The window is laid out at <see cref="Width"/> by <see cref="Height"/>
    /// and rendered at <see cref="Scale"/> times that, so text stays sharp when the video zooms in. Positions in the
    /// timeline are in the window's own units, from its top left.
    /// </summary>
    private sealed class GuideRecorder
    {
        public const double Width = 1600, Height = 880, Scale = 2;
        private readonly Window _window;
        private readonly string _folder;
        private readonly List<Dictionary<string, object?>> _steps = [];
        private readonly List<Dictionary<string, object?>> _beats = [];
        private byte[]? _lastHash;
        private string? _lastFrame;
        private Point? _pointer;
        private Rect? _focus;
        private readonly HashSet<IntPtr> _openPopups = [];
        private Window? _front;

        public GuideRecorder(Window window, string folder)
        {
            _window = window;
            _folder = folder;
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Directory.CreateDirectory(folder);
        }

        public int Shots => _steps.Count;
        public int Frames { get; private set; }
        private FrameworkElement Content => (FrameworkElement)_window.Content;

        /// <summary>Starts a beat: one caption on screen and one spoken passage, over the steps that follow it.</summary>
        public void Beat(string caption, string say)
        {
            _beats.Add(new() { ["caption"] = caption, ["say"] = say });
            _focus = null;
        }

        /// <summary>The part of the window the video should show from now on in this beat; null shows all of it.</summary>
        public void Focus(FrameworkElement? element, double margin = 24) => _focus = element is null ? null : Inflate(BoundsOf(element), margin);
        public void Focus(Rect? area) => _focus = area;
        /// <summary>Shows the smallest part of the window that holds all the elements.</summary>
        public void Focus(double margin, params FrameworkElement[] elements) => _focus = Inflate(elements.Select(BoundsOf).Aggregate((a, b) => Rect.Union(a, b)), margin);

        /// <summary>Keeps the window as it is now. Weight says how long it stays, relative to the beat's other steps.</summary>
        public async Task Hold(double weight = 1, string kind = "hold")
        {
            await Settle();
            Keep(kind, weight, click: false);
        }

        public async Task PointAt(FrameworkElement element, double weight = 0.6)
        {
            await MoveTo(element);
            await Hold(weight);
        }

        /// <summary>
        /// Shows another window of WpfStudio over the main one from now on, its content's top left at <paramref name="at"/>, and finds
        /// elements in it too; null shows the main window alone again.
        /// </summary>
        public async Task BringAsync(Window? window, Point at = default)
        {
            _front = window;
            if (window is null) return;
            await Settle();
            var now = BoundsOf((FrameworkElement)window.Content).TopLeft;
            window.Left += at.X - now.X;
            window.Top += at.Y - now.Y;
            await Settle();
        }

        /// <summary>Points at the element, presses it the way UI Automation would, and keeps the result.</summary>
        public Task Click(FrameworkElement element, double weight = 0.8) => Click(element, () => Press(element), weight);

        /// <summary>Points at the element and presses it; <paramref name="act"/> does what the press does, for controls UI Automation cannot press.</summary>
        public async Task Click(FrameworkElement element, Action act, double weight = 0.8)
        {
            await MoveTo(element);
            Keep("press", 0.35, click: true);
            act();
            await Hold(weight, "click");
        }

        public async Task DoubleClick(FrameworkElement element, Action act, double weight = 0.8)
        {
            await MoveTo(element);
            Keep("press", 0.2, click: true);
            Keep("press", 0.35, click: true);
            act();
            await Hold(weight, "click");
        }

        /// <summary>Right-clicks the element and opens the context menu of <paramref name="owner"/>, the element itself by default, at the pointer.</summary>
        public async Task RightClick(FrameworkElement element, FrameworkElement? owner = null, double weight = 0.8)
        {
            owner ??= element;
            await MoveTo(element);
            Keep("press", 0.35, click: true);
            var menu = owner.ContextMenu ?? throw new InvalidOperationException($"{owner.GetType().Name} has no context menu.");
            var at = element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), owner);
            menu.PlacementTarget = owner;
            menu.Placement = PlacementMode.Relative;
            (menu.HorizontalOffset, menu.VerticalOffset) = (at.X, at.Y);
            menu.IsOpen = true;
            await Hold(weight, "click");
        }

        /// <summary>Opens the drop-down list and picks the item that shows <paramref name="label"/>.</summary>
        public async Task Choose(ComboBox box, string label, double weight = 0.8)
        {
            await Click(box, () => box.IsDropDownOpen = true, 0.7);
            var item = FindAll<ComboBoxItem>(item => ItemsControl.ItemsControlFromItemContainer(item) == box && LabelOf(item) == label).FirstOrDefault()
                ?? throw new InvalidOperationException($"The list has no item '{label}'.");
            await Click(item, () => { box.SelectedItem = box.ItemContainerGenerator.ItemFromContainer(item); box.IsDropDownOpen = false; }, weight);
        }

        /// <summary>Clicks into a text box, then types into it a few characters at a time, keeping a frame after each group.</summary>
        public async Task Type(TextBox box, string text, int perFrame = 2, bool replace = true)
        {
            await MoveTo(box);
            Keep("press", 0.3, click: true);
            box.Focus();
            var start = replace ? "" : box.Text;
            for (var i = Math.Min(perFrame, text.Length); ; i = Math.Min(i + perFrame, text.Length))
            {
                box.Text = start + text[..i];
                box.CaretIndex = box.Text.Length;
                await Settle();
                Keep("type", 0.12 * perFrame, click: false);
                if (i == text.Length) break;
            }
        }

        public async Task Type(PasswordBox box, string text, int perFrame = 2)
        {
            await MoveTo(box);
            Keep("press", 0.3, click: true);
            box.Focus();
            for (var i = Math.Min(perFrame, text.Length); ; i = Math.Min(i + perFrame, text.Length))
            {
                box.Password = text[..i];
                await Settle();
                Keep("type", 0.12 * perFrame, click: false);
                if (i == text.Length) break;
            }
        }

        /// <summary>Scrolls the element into view and moves the pointer to it, keeping the travel as a step of its own.</summary>
        private async Task MoveTo(FrameworkElement element)
        {
            element.BringIntoView();
            await Settle();
            var target = Center(element);
            if (_pointer == target) return;
            _pointer = target;
            Keep("move", 0.6, click: false);
        }

        private static string? LabelOf(ContentControl item) => item.Content as string ?? Descendants<TextBlock>(item).FirstOrDefault()?.Text;

        /// <summary>Waits for the shell, keeping a frame now and then so the video shows the work in progress.</summary>
        public async Task Until(Func<bool> condition, string what, double seconds = 60)
        {
            var clock = Stopwatch.StartNew();
            var shown = TimeSpan.Zero;
            while (!condition())
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Waited {seconds} s for {what}.");
                if (clock.Elapsed - shown > TimeSpan.FromSeconds(0.5)) { await Hold(0.3, "wait"); shown = clock.Elapsed; }
                await Task.Delay(50);
            }
        }

        public T Find<T>(Func<T, bool>? match = null) where T : DependencyObject =>
            FindAll(match).FirstOrDefault() ?? throw new InvalidOperationException($"No visible {typeof(T).Name} matched.");

        public T Named<T>(string name) where T : FrameworkElement => Find<T>(element => IsNamed(element, name));

        /// <summary>A visible element inside <paramref name="within"/> with that automation name, tool tip, content or header.</summary>
        public static T Named<T>(DependencyObject within, string name) where T : FrameworkElement =>
            Descendants<T>(within).FirstOrDefault(element => element.IsVisible && IsNamed(element, name)) ?? throw new InvalidOperationException($"No visible {typeof(T).Name} is called {name}.");

        private static bool IsNamed(FrameworkElement element, string name) =>
            AutomationProperties.GetName(element) == name || element.ToolTip as string == name || (element as ContentControl)?.Content as string == name || (element as HeaderedItemsControl)?.Header as string == name;

        public IEnumerable<T> FindAll<T>(Func<T, bool>? match = null) where T : DependencyObject =>
            Roots().SelectMany(Descendants<T>).Where(element => element is not UIElement { IsVisible: false } && (match is null || match(element)));

        public void Save(string scene)
        {
            var timeline = new Dictionary<string, object?>
            {
                ["scene"] = scene, ["width"] = Width, ["height"] = Height, ["scale"] = Scale, ["beats"] = _beats, ["steps"] = _steps,
            };
            File.WriteAllText(Path.Combine(_folder, "timeline.json"), JsonSerializer.Serialize(timeline, IndentedJson));
        }

        private void Keep(string kind, double weight, bool click)
        {
            if (_beats.Count == 0) throw new InvalidOperationException("Start a beat before the first step.");
            _steps.Add(new()
            {
                ["frame"] = Capture(), ["kind"] = kind, ["weight"] = weight, ["beat"] = _beats.Count - 1, ["click"] = click,
                ["pointer"] = _pointer is { } p ? new[] { Math.Round(p.X, 1), Math.Round(p.Y, 1) } : null,
                ["focus"] = _focus is { } f ? new[] { Math.Round(f.X, 1), Math.Round(f.Y, 1), Math.Round(f.Width, 1), Math.Round(f.Height, 1) } : null,
            });
        }

        private async Task Settle()
        {
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(60);
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            // A pop-up fades or slides in when it opens and may fade out after it closes: a frame taken meanwhile would
            // show it half drawn, see-through. So while any is on screen, or one has just gone, let the animation end.
            var open = Popups().Select(popup => popup.Handle).ToHashSet();
            var changed = !open.SetEquals(_openPopups);
            _openPopups.Clear();
            _openPopups.UnionWith(open);
            if (changed || open.Count > 0)
            {
                await Task.Delay(400);
                await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
        }

        /// <summary>Renders the window and its open pop-ups into one picture; an unchanged picture reuses the last file.</summary>
        private string Capture()
        {
            var content = Content;
            content.UpdateLayout();
            var layers = new DrawingVisual();
            using (var context = layers.RenderOpen())
            {
                context.DrawRectangle(Brushes.Black, null, new Rect(0, 0, Width, Height));
                context.DrawImage(Render(content, content.ActualWidth, content.ActualHeight), new Rect(0, 0, content.ActualWidth, content.ActualHeight));
                if (_front is { } front) DrawFront(context, front);
                foreach (var (_, popup, bounds) in Popups())
                    context.DrawImage(Render(popup, bounds.Width, bounds.Height), bounds);
            }
            var picture = new RenderTargetBitmap((int)(Width * Scale), (int)(Height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            picture.Render(layers);
            var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            var hash = SHA256.HashData(pixels);
            if (_lastFrame is not null && _lastHash is not null && hash.AsSpan().SequenceEqual(_lastHash)) return _lastFrame;
            var file = $"{++Frames:D4}.png";
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using (var stream = File.Create(Path.Combine(_folder, file))) encoder.Save(stream);
            (_lastHash, _lastFrame) = (hash, file);
            return file;
        }

        /// <summary>
        /// Draws the window brought to the front. Its title bar is Windows' own, which WPF cannot render, so a plain one stands for it.
        /// So does the picture of a live view for the view itself, which is a window of another process inside this one.
        /// </summary>
        private void DrawFront(DrawingContext context, Window front)
        {
            const double Bar = 32;
            var content = (FrameworkElement)front.Content;
            content.UpdateLayout();
            var bounds = BoundsOf(content);
            var frame = new Rect(bounds.X, bounds.Y - Bar, bounds.Width, bounds.Height + Bar);
            for (var spread = 14; spread > 0; spread -= 2)
                context.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(16, 0, 0, 0)), null, new Rect(frame.X - spread, frame.Y - spread + 6, frame.Width + 2 * spread, frame.Height + 2 * spread), 8 + spread, 8 + spread);
            Brush Themed(string key) => (Brush)front.FindResource(key);
            context.DrawRoundedRectangle(Themed("SurfaceBrush"), new Pen(Themed("StrongBorderBrush"), 1), Rect.Inflate(frame, 0.5, 0.5), 7, 7);
            context.DrawRectangle(front.Background, null, bounds);
            if (front.Icon is { } icon) context.DrawImage(icon, new Rect(frame.X + 10, frame.Y + 8, 16, 16));
            var title = new FormattedText(front.Title, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Themed("TextBrush"), Scale);
            context.DrawText(title, new Point(frame.X + 34, frame.Y + (Bar - title.Height) / 2));
            var line = new Pen(Themed("TextBrush"), 1);
            var (right, middle) = (frame.Right - 23, frame.Y + Bar / 2);
            context.DrawLine(line, new Point(right - 5, middle - 5), new Point(right + 5, middle + 5));
            context.DrawLine(line, new Point(right - 5, middle + 5), new Point(right + 5, middle - 5));
            context.DrawRectangle(null, line, new Rect(right - 51, middle - 5, 10, 10));
            context.DrawLine(line, new Point(right - 97, middle), new Point(right - 87, middle));
            context.DrawImage(Render(content, content.ActualWidth, content.ActualHeight), bounds);
            if (front.DataContext is ShowcaseViewModel { IsLive: true, Picture: { } png } && Descendants<NativePreviewPane>(content).FirstOrDefault(pane => pane.IsVisible) is { } live)
                context.DrawImage(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), BoundsOf(live.Surface));
        }

        private static BitmapSource Render(Visual visual, double width, double height)
        {
            var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(width * Scale)), Math.Max(1, (int)Math.Ceiling(height * Scale)), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return bitmap;
        }

        /// <summary>The window's visible pop-ups (menus, lists, tool tips, the palette), bottom first, in the window's units.</summary>
        private IEnumerable<(IntPtr Handle, Visual Root, Rect Bounds)> Popups()
        {
            var order = new List<IntPtr>();
            EnumWindows((handle, _) => { order.Add(handle); return true; }, IntPtr.Zero);
            var sources = PresentationSource.CurrentSources.OfType<HwndSource>()
                .Where(source => !source.IsDisposed && source.RootVisual is FrameworkElement { } root && root.GetType().Name == "PopupRoot" && IsWindowVisible(source.Handle))
                .OrderByDescending(source => order.IndexOf(source.Handle));
            foreach (var source in sources)
            {
                GetWindowRect(source.Handle, out var rect);
                var topLeft = ToWindow(new Point(rect.Left, rect.Top));
                var bottomRight = ToWindow(new Point(rect.Right, rect.Bottom));
                yield return (source.Handle, source.RootVisual, new Rect(topLeft, bottomRight));
            }
        }

        private IEnumerable<DependencyObject> Roots() =>
            new DependencyObject?[] { Content, _front?.Content as DependencyObject }.OfType<DependencyObject>().Concat(Popups().Select(popup => (DependencyObject)popup.Root));

        private Rect BoundsOf(FrameworkElement element)
        {
            var topLeft = ToWindow(element.PointToScreen(new Point(0, 0)));
            var bottomRight = ToWindow(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
            return new Rect(topLeft, bottomRight);
        }

        private Point Center(FrameworkElement element)
        {
            var bounds = BoundsOf(element);
            return new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        }

        private static Rect Inflate(Rect rect, double margin)
        {
            rect.Inflate(margin, margin);
            return Rect.Intersect(rect, new Rect(0, 0, Width, Height));
        }

        /// <summary>A point on the screen, in physical pixels, in the window's units from its top left.</summary>
        private Point ToWindow(Point screen)
        {
            var origin = Content.PointToScreen(new Point(0, 0));
            var dip = VisualTreeHelper.GetDpi(Content).PixelsPerDip;
            return new Point((screen.X - origin.X) / dip, (screen.Y - origin.Y) / dip);
        }

        private static void Press(FrameworkElement element)
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(element) ?? throw new InvalidOperationException($"{element.GetType().Name} cannot be pressed.");
            switch (peer.GetPattern(PatternInterface.Invoke), peer.GetPattern(PatternInterface.Toggle), peer.GetPattern(PatternInterface.SelectionItem), peer.GetPattern(PatternInterface.ExpandCollapse))
            {
                case (IInvokeProvider invoke, _, _, _): invoke.Invoke(); break;
                case (_, IToggleProvider toggle, _, _): toggle.Toggle(); break;
                case (_, _, ISelectionItemProvider item, _): item.Select(); break;
                case (_, _, _, IExpandCollapseProvider expand):
                    if (expand.ExpandCollapseState == ExpandCollapseState.Collapsed) expand.Expand(); else expand.Collapse();
                    break;
                default: throw new InvalidOperationException($"{element.GetType().Name} has nothing to press.");
            }
        }

        private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    }
}
