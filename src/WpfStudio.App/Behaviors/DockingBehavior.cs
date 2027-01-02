using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AvalonDock;
using AvalonDock.Controls;
using AvalonDock.Core;
using AvalonDock.Layout;
using AvalonDock.Serializer.Xml;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Translation;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.WindowLayouts;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.IO;

namespace WpfStudio.App.Behaviors;

/// <summary>View-only docking lifecycle, serialization and document close coordination.</summary>
public static class DockingBehavior
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.RegisterAttached("Shell", typeof(ShellViewModel), typeof(DockingBehavior), new PropertyMetadata(null, ShellChanged));
    private static readonly DependencyProperty ContextProperty = DependencyProperty.RegisterAttached("Context", typeof(Context), typeof(DockingBehavior));
    public static void SetShell(DependencyObject target, ShellViewModel? value) => target.SetValue(ShellProperty, value);
    public static ShellViewModel? GetShell(DependencyObject target) => (ShellViewModel?)target.GetValue(ShellProperty);
    /// <summary>Gives the group a tool pane is in most of the window, or its own size back.</summary>
    internal static void ToggleRoom(DockingManager manager, LayoutContent pane) => (manager.GetValue(ContextProperty) as Context)?.ToggleRoom(pane);
    public static void RestoreLayout(DockingManager manager) => (manager.GetValue(ContextProperty) as Context)?.Restore();
    private static void ShellChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not DockingManager manager) return;
        if (manager.GetValue(ContextProperty) is Context previous) previous.Dispose();
        manager.SetValue(ContextProperty, args.NewValue is ShellViewModel shell ? new Context(manager, shell) : null);
    }
    private sealed class Context : IDisposable, IWindowLayoutSurface
    {
        private readonly DockingManager manager;
        private readonly ShellViewModel shell;
        private readonly Dictionary<string, object> staticContent = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> staticTitles = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<IDocumentTab> closing = [];
        private readonly LentHeights heights;
        private readonly PaneRoom room;
        private byte[]? defaultLayout;
        private object? welcomeContent;
        private bool restoring;
        private string LayoutPath => Path.Combine(shell.DataFolder, "layout.xml");
        public Context(DockingManager manager, ShellViewModel shell)
        {
            this.manager = manager; this.shell = shell;
            heights = new(() => manager.ActualHeight);
            room = new(() => manager.RenderSize, heights);
            manager.Loaded += Loaded;
            manager.DocumentClosing += DocumentClosing;
            manager.ActiveContentChanged += ActiveChanged;
            shell.PropertyChanged += PropertyChanged;
            shell.Documents.CollectionChanged += DocumentsChanged;
            shell.Images.PropertyChanged += ActiveImageChanged;
            shell.Images.Items.CollectionChanged += DocumentsChanged;
            shell.ToolRequested += ShowTool;
            shell.WorkbenchCloseRequested += CloseWorkbench;
            shell.LayoutSaveRequested += Save;
            shell.ToolPanesToggleRequested += ToggleToolPanes;
            shell.PaneRoomToggleRequested += ToggleRoom;
            shell.LayoutRestoreRequested += Restore;
            shell.LayoutResetRequested += Reset;
            shell.WindowLayouts.Attach(this);
            shell.Messenger.Register<Context, ThemeChangedMessage>(this, static (context, message) => context.ApplyTheme(message.Palette));
            shell.Messenger.Register<Context, ClosePaneMessage>(this, static (context, message) => context.ClosePane(message.PaneId));
            if (manager.IsLoaded) Capture();
        }
        private void Loaded(object sender, RoutedEventArgs args) => Capture();
        private void Capture()
        {
            if (defaultLayout is not null) return;
            // Package and Git workbenches need document-sized space. Retain their
            // views here so closing/reopening tabs preserves feature state. As content,
            // a view model would get a new view whenever the layout rebuilds its items.
            // The view is built when its pane is first shown and kept from then on, because its content and its template
            // never change. Building all of the views here took most of the time the window needed to show.
            foreach (var pane in shell.RetainedPanes)
            {
                staticContent[pane.ContentId] = new Controls.DeferredContent
                {
                    Content = pane.Model, DataContext = pane.Model,
                    ContentTemplate = (DataTemplate)manager.FindResource(new DataTemplateKey(pane.Model.GetType())),
                };
                staticTitles[pane.ContentId] = pane.Title;
            }
            foreach (var content in manager.Layout.Descendents().OfType<LayoutContent>().Where(x => x.Content is not IDocumentTab && !string.IsNullOrEmpty(x.ContentId)))
            {
                if (content.Content is null) continue;
                if (content.Content is FrameworkElement view)
                {
                    KeepDataContext(view);
                }
                staticContent[content.ContentId] = content.Content;
                staticTitles[content.ContentId] = content.Title;
                if (content.ContentId == Workbenches.Welcome) welcomeContent = content.Content;
            }
            using var stream = new MemoryStream(); new XmlLayoutSerializer(manager).Serialize(stream); defaultLayout = stream.ToArray();
            ApplyTheme(shell.Theme.Palette);
            SynchronizeDocuments();
        }

        /// <summary>
        /// Gives a view that would inherit its data context the shell directly. AvalonDock takes the views out of its logical tree while it
        /// replaces a layout, and until they are back they would inherit the pane's own layout object: every binding in them
        /// failed, and Solution Explorer and the other lists were emptied and built again.
        /// </summary>
        private void KeepDataContext(FrameworkElement view)
        {
            if (view.ReadLocalValue(FrameworkElement.DataContextProperty) != DependencyProperty.UnsetValue)
            {
                return;
            }

            var shellOfManager = new Binding
            {
                Source = manager,
                Path = new PropertyPath(ShellProperty)
            };
            view.SetBinding(FrameworkElement.DataContextProperty, shellOfManager);
        }

        private void ApplyTheme(Palette palette)
        {
            if (manager.Theme is not Controls.StudioDockTheme current || current.Palette != palette) manager.Theme = new Controls.StudioDockTheme(palette);
        }
        private void PropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(ShellViewModel.ActiveDocument) && shell.ActiveDocument is { } active && !ReferenceEquals(manager.ActiveContent, active)) manager.ActiveContent = active;
        }
        private void ActiveImageChanged(object? sender, PropertyChangedEventArgs args)
        {
            // A new image has no tab in the layout yet. Synchronizing adds it, and puts it in front then.
            if (args.PropertyName == nameof(ImageDocumentsViewModel.Active) && shell.Images.Active is { } active && !ReferenceEquals(manager.ActiveContent, active)
                && manager.Layout.Descendents().OfType<LayoutDocument>().Any(document => ReferenceEquals(document.Content, active))) manager.ActiveContent = active;
        }
        private void ActiveChanged(object? sender, EventArgs args)
        {
            if (restoring) return;
            if (manager.ActiveContent is EditorViewModel editor)
            {
                if (!ReferenceEquals(shell.ActiveDocument, editor)) shell.ActiveDocument = editor;
            }
            else if (manager.ActiveContent is ImageDocumentViewModel image) shell.Images.Active = image;
            else if (manager.Layout.Descendents().OfType<LayoutDocument>().FirstOrDefault(d => ReferenceEquals(d.Content, manager.ActiveContent)) is { } document)
                shell.ActivateWorkbench(Workbenches.IsDocument(document.ContentId) ? document.ContentId : null);
        }
        private void DocumentsChanged(object? sender, NotifyCollectionChangedEventArgs args) => _ = manager.Dispatcher.BeginInvoke(SynchronizeDocuments);
        private void SynchronizeDocuments()
        {
            if (restoring || defaultLayout is null) return;
            var documents = manager.Layout.Descendents().OfType<LayoutDocument>().ToArray();
            var tabs = shell.OpenTabs;
            foreach (var document in documents)
            {
                if (document.Content is not IDocumentTab tab) continue;
                if (!tabs.Contains(tab)) { document.Parent?.RemoveChild(document); continue; }
                document.ContentId = tab.ContentId;
                document.Title = tab.Title;
            }
            var pane = manager.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault();
            if (pane is null) return;
            var requestedTab = shell.ActiveTab;
            var activateNewTab = false;
            foreach (var tab in tabs.Where(tab => !manager.Layout.Descendents().OfType<LayoutDocument>().Any(x => ReferenceEquals(x.Content, tab))))
            {
                pane.Children.Add(new LayoutDocument { Content = tab, ContentId = tab.ContentId, Title = tab.Title });
                activateNewTab |= ReferenceEquals(requestedTab, tab);
            }
            var welcome = manager.Layout.Descendents().OfType<LayoutDocument>().FirstOrDefault(x => x.ContentId == Workbenches.Welcome);
            if (tabs.Count > 0 && welcome is not null) welcome.Parent?.RemoveChild(welcome);
            else if (tabs.Count == 0 && welcome is null && welcomeContent is not null) pane.Children.Add(new LayoutDocument { Content = welcomeContent, ContentId = Workbenches.Welcome, Title = "Start", CanClose = false });
            if (requestedTab is not null && (activateNewTab || manager.ActiveContent is null)) manager.ActiveContent = requestedTab;
        }
#pragma warning disable VSTHRD100 // A WPF event must cancel synchronously; the awaits below are guarded.
        private async void DocumentClosing(object? sender, DocumentClosingEventArgs args)
#pragma warning restore VSTHRD100
        {
            if (args.Document.Content is not IDocumentTab tab)
            {
                if (Workbenches.IsDocument(args.Document.ContentId))
                {
                    var workbench = args.Document;
                    var pane = workbench.Parent as LayoutDocumentPane;
                    _ = manager.Dispatcher.BeginInvoke(() => UpdateAfterWorkbenchClose(workbench, pane));
                }
                return;
            }
            args.Cancel = true;
            if (!closing.Add(tab)) return;
            try
            {
                if (tab is ImageDocumentViewModel image) shell.CloseImage(image);
                else if (tab is EditorViewModel document) await shell.CloseDocumentAsync(document);
            }
            catch (Exception ex) { shell.Status = "Could not close document: " + ex.Message; }
            finally { closing.Remove(tab); }
        }
        private void CloseWorkbench(string name)
        {
            var document = manager.Layout.Descendents().OfType<LayoutDocument>().FirstOrDefault(d => d.ContentId == name);
            if (document?.CanClose == true)
            {
                var pane = document.Parent as LayoutDocumentPane;
                document.Close();
                UpdateAfterWorkbenchClose(document, pane);
            }
        }
        private void UpdateAfterWorkbenchClose(LayoutDocument closed, LayoutDocumentPane? pane)
        {
            if (manager.Layout.Descendents().OfType<LayoutDocument>().Contains(closed) || shell.ActiveWorkbench != closed.ContentId) return;
            var selected = pane?.Children.FirstOrDefault(d => d.IsSelected)
                ?? manager.Layout.Descendents().OfType<LayoutDocument>().FirstOrDefault(d => d.IsSelected);
            if (selected?.Content is EditorViewModel editor) shell.ActiveDocument = editor;
            else if (selected?.Content is ImageDocumentViewModel image) shell.Images.Active = image;
            else shell.ActivateWorkbench(Workbenches.IsDocument(selected?.ContentId) ? selected!.ContentId : null);
        }
        private void ShowTool(string name)
        {
            var id = Workbenches.Canonical(name);
            if (Workbenches.IsDocument(id))
            {
                Capture();
                var document = manager.Layout.Descendents().OfType<LayoutDocument>().FirstOrDefault(d => d.ContentId == id);
                if (document == null && manager.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault() is { } pane && staticContent.TryGetValue(id, out var workbench))
                {
                    document = new LayoutDocument { ContentId = id, Title = staticTitles[id], Content = workbench, CanClose = true };
                    pane.Children.Add(document);
                }
                if (document != null) { document.IsSelected = true; document.IsActive = true; }
                return;
            }
            var tool = manager.Layout.Descendents().OfType<LayoutAnchorable>().Concat(manager.Layout.Hidden).FirstOrDefault(x => x.ContentId == id);
            if (tool is null && PaneIds.IsOfExtension(id))
            {
                tool = AddExtensionPane(id);
            }
            else if (tool is null && staticContent.TryGetValue(id, out var content))
            {
                tool = new LayoutAnchorable { ContentId = id, Content = content, Title = staticTitles[id], CanClose = false };
                if (id is Workbenches.Designer or Workbenches.LiveInspection && manager.Layout.Descendents().OfType<LayoutAnchorable>()
                    .FirstOrDefault(candidate => candidate.ContentId == Workbenches.Output)?.Parent is LayoutAnchorablePane bottomPane)
                    bottomPane.Children.Add(tool);
                else tool.AddToLayout(manager, AnchorableShowStrategy.Bottom | AnchorableShowStrategy.Most);
            }
            if (tool is null) return;
            if (tool.IsHidden) tool.Show();
            if (tool.IsAutoHidden) tool.ToggleAutoHide();
            if (tool.Parent is LayoutAnchorablePane home) heights.Give(home, id);
            tool.IsSelected = true; tool.IsActive = true;
        }

        private LayoutAnchorable AddExtensionPane(string id)
        {
            var model = shell.Features.Extensions.Added.Panes.For(id, id);
            var tool = new LayoutAnchorable { ContentId = id, CanClose = false };
            FillExtensionPane(tool, model.Title);
            // Beside WpfStudio's own pane on that side, as a tab. A new pane of its own would take a strip from all others.
            var (neighbour, side) = model.Side switch
            {
                PaneSide.Left  => (Workbenches.Explorer, AnchorableShowStrategy.Left),
                PaneSide.Right => (Workbenches.WpfTools, AnchorableShowStrategy.Right),
                _              => (Workbenches.Output, AnchorableShowStrategy.Bottom)
            };
            if (FindPane(neighbour)?.Parent is LayoutAnchorablePane home)
            {
                home.Children.Add(tool);
            }
            else
            {
                tool.AddToLayout(manager, side | AnchorableShowStrategy.Most);
            }

            if (model.Side == PaneSide.Document)
            {
                tool.DockAsDocument();
            }

            return tool;
        }

        /// <summary>
        /// Gives a pane of an extension its content and title. The extension may not be there yet, or not any more: the pane says so and keeps its place.
        /// </summary>
        private void FillExtensionPane(LayoutContent pane, string title)
        {
            var model = shell.Features.Extensions.Added.Panes.For(pane.ContentId, title);
            if (!staticContent.TryGetValue(pane.ContentId, out var content))
            {
                content = new Controls.DeferredContent
                {
                    Content = model,
                    DataContext = model,
                    ContentTemplate = (DataTemplate)manager.FindResource(new DataTemplateKey(typeof(ExtensionPaneViewModel)))
                };
                staticContent[pane.ContentId] = content;
                staticTitles[pane.ContentId] = title;
            }

            pane.Content = content;
            BindingOperations.SetBinding(pane, LayoutContent.TitleProperty, new Binding(nameof(ExtensionPaneViewModel.Title)) { Source = model });
        }

        private void ClosePane(string id) => FindPane(id)?.Hide();

        private LayoutAnchorable? FindPane(string id) => manager
            .Layout
            .Descendents()
            .OfType<LayoutAnchorable>()
            .FirstOrDefault(pane => pane.ContentId == id);

        // One pane of each group that ToggleToolPanes put away.
        private readonly List<LayoutAnchorable> putAway = [];

        /// <summary>Puts every docked tool pane away to the edges of the window, or brings back those that this put away.</summary>
        private void ToggleToolPanes()
        {
            var back = putAway.Where(pane => pane.IsAutoHidden).ToArray();
            putAway.Clear();
            if (back.Length > 0)
            {
                foreach (var pane in back) pane.ToggleAutoHide();
                return;
            }
            var groups = manager.Layout.Descendents().OfType<LayoutAnchorablePane>().Where(group => group.IsVisible && group.Children.Any(pane => pane.CanAutoHide)).ToArray();
            if (groups.Length == 0) return;
            foreach (var group in groups)
            {
                // The front pane of a group takes the others with it.
                var front = group.SelectedContent as LayoutAnchorable ?? group.Children[0];
                putAway.Add(front);
                front.ToggleAutoHide();
            }
            if (shell.ActiveTab is { } tab) manager.ActiveContent = tab;
        }

        public void ToggleRoom(LayoutContent pane)
        {
            if (!room.Toggle(pane)) shell.Status = $"{pane.Title} has nothing beside it to take room from";
        }

        // The pane worked in last, or the bottom one, where most of those that need room are.
        private void ToggleRoom()
        {
            var panes = manager.Layout.Descendents().OfType<LayoutAnchorable>().Where(pane => pane is { IsSelected: true, IsAutoHidden: false, IsFloating: false }).ToArray();
            var pane = panes.FirstOrDefault(pane => pane.Parent is LayoutAnchorablePane group && PaneRoom.GetIsEnlarged(group))
                ?? panes.FirstOrDefault(pane => pane.IsActive)
                ?? panes.OfType<LayoutAnchorable>().FirstOrDefault(pane => pane.Parent.Parent is LayoutPanel { Orientation: Orientation.Vertical })
                ?? panes.FirstOrDefault();
            if (pane is null) shell.Status = "Open a tool pane to enlarge it";
            else ToggleRoom(pane);
        }

        /// <summary>
        /// Runs with the panes that <see cref="ToggleToolPanes"/> put away in their places. That they are away is for a while, but what
        /// was brought back or moved by hand since then is how the user arranged the window.
        /// </summary>
        private void WithPanesBack(Action action)
        {
            var away = putAway.Where(pane => pane.IsAutoHidden).ToArray();
            if (away.Length == 0)
            {
                action();
                return;
            }
            var active = manager.ActiveContent;
            var wasRestoring = restoring;
            restoring = true;
            try
            {
                foreach (var pane in away)
                {
                    pane.ToggleAutoHide();
                    pane.IsSelected = true;
                }
                action();
            }
            finally
            {
                foreach (var pane in away.Where(pane => !pane.IsAutoHidden)) pane.ToggleAutoHide();
                if (!ReferenceEquals(manager.ActiveContent, active)) manager.ActiveContent = active;
                restoring = wasRestoring;
            }
        }

        // What a pane was lent, and what it was given for a while, is not how the user arranged the window.
        private void AtOwnSize(Action action) => room.AtOwnSize(() => heights.AtOwnHeight(action));

        private void ForgetSizes()
        {
            room.ForgetAll();
            heights.ForgetAll();
        }

        private void Save()
        {
            try
            {
                Capture(); SynchronizeDocuments();
                Directory.CreateDirectory(Path.GetDirectoryName(LayoutPath)!);
                var temporary = LayoutPath + ".tmp";
                // While a layout rule shows its layout, the arrangement to start with next time is the one from before it.
                if (shell.WindowLayouts.EditingLayout(this) is { } editing) File.WriteAllText(temporary, editing);
                else WithPanesBack(() => AtOwnSize(() => new XmlLayoutSerializer(manager).Serialize(temporary)));
                File.Move(temporary, LayoutPath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { shell.Status = "Could not save docking layout: " + ex.Message; }
        }
        public void Restore()
        {
            Capture();
            if (!File.Exists(LayoutPath)) return;
            try { using var stream = SharedFile.OpenRead(LayoutPath); RestoreFrom(stream); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Xml.XmlException) { shell.Status = "Saved layout could not be restored. Using the default layout."; Reset(); }
        }
        private void Reset()
        {
            Capture(); if (defaultLayout is null) return;
            try { using var stream = new MemoryStream(defaultLayout); RestoreFrom(stream); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { shell.Status = "The default docking layout could not be applied: " + ex.Message; }
        }
        // ------------------------------------------------------------------ Named window layouts, in the same serialisation as the saved layout
        string? IWindowLayoutSurface.DefaultLayout { get { Capture(); return defaultLayout is null ? null : Text(defaultLayout); } }
        string? IWindowLayoutSurface.CaptureLayout()
        {
            Capture(); if (defaultLayout is null) return null;
            SynchronizeDocuments();
            using var stream = new MemoryStream();
            AtOwnSize(() => new XmlLayoutSerializer(manager).Serialize(stream));
            return Text(stream.ToArray());
        }
        bool IWindowLayoutSurface.ApplyLayout(string layout)
        {
            Capture(); if (defaultLayout is null) return false;
            var focused = manager.ActiveContent;
            try { using var stream = new MemoryStream(Encoding.UTF8.GetBytes(layout)); RestoreFrom(stream); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { shell.Status = "The window layout could not be applied: " + ex.Message; Reset(); return false; }
            // The keyboard stays on the tab or pane it was on when the layout still shows it, and goes to the active editor when not.
            if (focused is null) return true;
            var shown = manager.Layout.Descendents().OfType<LayoutContent>().Any(content => ReferenceEquals(content.Content, focused) && content is not LayoutAnchorable { IsVisible: false });
            var keep = shown ? focused : shell.ActiveTab;
            if (keep is not null && !ReferenceEquals(manager.ActiveContent, keep)) manager.ActiveContent = keep;
            return true;
        }
        private static string Text(byte[] serialised) { using var reader = new StreamReader(new MemoryStream(serialised), Encoding.UTF8, detectEncodingFromByteOrderMarks: true); return reader.ReadToEnd(); }
        private void RestoreFrom(Stream stream)
        {
            restoring = true;
            putAway.Clear();
            ForgetSizes();
            try
            {
                var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var serializer = new XmlLayoutSerializer(manager) { UnresolvedContentHandling = UnresolvedContentHandling.Remove };
                serializer.LayoutSerializationCallback += (_, args) =>
                {
                    var id = args.Model.ContentId;
                    // A pane that replaced another takes its place in a layout saved before it existed, and only once.
                    if (id is not null && Workbenches.FromSavedLayout(id) is var current && current != id && staticContent.ContainsKey(current))
                    {
                        args.Model.ContentId = id = current;
                        args.Model.Title = staticTitles[current];
                    }
                    if (id == Workbenches.Agents && !placed.Add(id)) { args.Content = null!; args.Cancel = true; return; }
                    if (id == Workbenches.Welcome && shell.HasDocuments) { args.Cancel = true; return; }
                    var tab = shell.OpenTabs.FirstOrDefault(x => string.Equals(x.ContentId, id, StringComparison.OrdinalIgnoreCase));
                    if (tab is not null) args.Content = tab;
                    else if (PaneIds.IsOfExtension(id) && args.Model is LayoutContent pane)
                    {
                        FillExtensionPane(pane, pane.Title);
                        args.Content = pane.Content;
                    }
                    else if (id is not null && staticContent.TryGetValue(id, out var content)) args.Content = content;
                    else { args.Content = null!; args.Cancel = true; }
                };
                serializer.Deserialize(stream);
            }
            finally { restoring = false; }
            SynchronizeDocuments();
            ActiveChanged(manager, EventArgs.Empty);
        }
        public void Dispose()
        {
            manager.Loaded -= Loaded; manager.DocumentClosing -= DocumentClosing; manager.ActiveContentChanged -= ActiveChanged;
            shell.PropertyChanged -= PropertyChanged; shell.Documents.CollectionChanged -= DocumentsChanged;
            shell.Images.PropertyChanged -= ActiveImageChanged; shell.Images.Items.CollectionChanged -= DocumentsChanged;
            shell.WindowLayouts.Detach(this);
            ForgetSizes();
            shell.ToolRequested -= ShowTool; shell.WorkbenchCloseRequested -= CloseWorkbench; shell.LayoutSaveRequested -= Save; shell.ToolPanesToggleRequested -= ToggleToolPanes; shell.PaneRoomToggleRequested -= ToggleRoom; shell.LayoutRestoreRequested -= Restore; shell.LayoutResetRequested -= Reset; shell.Messenger.UnregisterAll(this);
        }
    }
}

/// <summary>Document model bindings apply exclusively to documents; tool headers retain their literal titles.</summary>
public sealed class DocumentDockStyleSelector : StyleSelector
{
    public Style? DocumentStyle { get; set; }
    public override Style? SelectStyle(object item, DependencyObject container) => container is LayoutDocumentItem && item is IDocumentTab ? DocumentStyle : null;
}
