using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.SvgImport;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf.SvgImport;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

public sealed class SvgImportTests
{
    private const string Triangle = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><path d='M12 2L2 22h20z' fill='#123456'/></svg>";

    /// <summary>Pictures for every writer branch; each is written in every form and options it allows, then loaded by WPF.</summary>
    private static readonly string[] Samples =
    [
        Triangle,
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='-4 -4 32 32'><style>.a{fill:#336699}</style><g class='a' transform='rotate(15 12 12)' opacity='.8'>" +
            "<rect x='2' y='2' width='20' height='10' rx='2'/><circle cx='12' cy='18' r='4' stroke='#000' stroke-width='1.5' stroke-dasharray='2 1' stroke-linecap='round'/></g></svg>",
        "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='100' height='50'>" +
            "<defs><linearGradient id='g' gradientTransform='rotate(45)' spreadMethod='reflect'><stop offset='0' stop-color='gold'/><stop offset='1' stop-color='rgba(0,0,0,.5)'/></linearGradient>" +
            "<radialGradient id='r' gradientUnits='userSpaceOnUse' cx='50' cy='25' r='20' fx='40' gradientTransform='scale(1 .5)'><stop stop-color='white'/><stop offset='1' stop-color='navy'/></radialGradient>" +
            "<clipPath id='c'><ellipse cx='50' cy='25' rx='45' ry='20'/></clipPath><path id='p' d='M0 0q10 10 20 0t20 0'/></defs>" +
            "<g clip-path='url(#c)'><rect width='100' height='50' fill='url(#g)'/><circle cx='50' cy='25' r='20' fill='url(#r)'/></g>" +
            "<use xlink:href='#p' x='10' y='30' fill='none' stroke='url(#g)' stroke-linejoin='bevel' stroke-dasharray='3 1' stroke-dashoffset='1'/>" +
            "<line x1='0' y1='49' x2='100' y2='49' stroke='red'/><polyline points='0,0 50,10 100,0' fill='none' stroke='blue' transform='skewX(10)'/>" +
            "<rect x='5' y='5' width='10' height='10' rx='2' ry='4' fill='none' stroke='green' stroke-width='2' clip-path='url(#c)'/></svg>",
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'><path fill-rule='evenodd' d='M8 0a8 8 0 100 16A8 8 0 008 0zm0 3a5 5 0 110 10A5 5 0 018 3z'/></svg>",
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><path d='M3 3h18v2H3z'/><path d='M3 9h18v2H3z' transform='rotate(10 12 10)'/><circle cx='12' cy='22' r='2' transform='scale(1 .8)'/></svg>",
        // Clip children that overlap and differ in rule are written as a union of CombinedGeometry.
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><clipPath id='u' clip-rule='evenodd'><rect width='12' height='12'/><rect x='6' y='6' width='12' height='12'/>" +
            "<circle cx='18' cy='18' r='4' clip-rule='nonzero'/></clipPath><g clip-path='url(#u)'><rect width='24' height='24' fill='teal'/></g>" +
            "<rect x='1' y='1' width='22' height='22' fill='none' stroke='red' clip-path='url(#u)'/></svg>",
    ];

    [Fact]
    public Task EveryGeneratedFormLoadsInWpf() => OnDispatcherAsync(() =>
    {
        int loaded = 0;
        foreach (var svg in Samples)
        {
            var picture = SvgImportReader.Read(svg);
            foreach (var settings in new[]
            {
                new SvgImportSettings(SvgImportOutput.DrawingImage),
                new SvgImportSettings(SvgImportOutput.DrawingImage, "Frozen", 0, Freeze: true),
                new SvgImportSettings(SvgImportOutput.Viewbox, Decimals: 4),
                new SvgImportSettings(SvgImportOutput.Viewbox, UseForeground: true),
                new SvgImportSettings(SvgImportOutput.PathData),
            })
            {
                var conversion = SvgImportConverter.Write(picture, settings);
                if (settings.Output == SvgImportOutput.PathData && picture.PathDataUnavailableReason is not null)
                {
                    Assert.False(conversion.Succeeded);
                    continue;
                }
                Assert.True(conversion.Succeeded, conversion.Error);
                var create = SvgImportPreviewLoader.Load(conversion.Xaml, settings.Output);
                for (int i = 0; i < 2; i++) Assert.NotNull(create(Brushes.Black));
                loaded++;
                // A dictionary saved from the result loads too.
                if (settings.Output != SvgImportOutput.Viewbox)
                    Assert.NotEmpty((System.Windows.ResourceDictionary)System.Windows.Markup.XamlReader.Parse(SvgImportConverter.ResourceDictionary(conversion.Xaml)));
            }
        }
        Assert.True(loaded >= 17, $"only {loaded} results loaded");
        return Task.CompletedTask;
    });

    [Fact]
    public Task FrozenDrawingImageLoadsAndForegroundBindsToTheHostingControl() => OnDispatcherAsync(async () =>
    {
        var frozen = SvgImportConverter.Convert(Triangle, new SvgImportSettings(Freeze: true));
        var image = Assert.IsType<Image>(SvgImportPreviewLoader.Load(frozen.Xaml, SvgImportOutput.DrawingImage)(Brushes.Black));
        Assert.True(((DrawingImage)image.Source).IsFrozen);

        var bound = SvgImportConverter.Convert(Triangle, new SvgImportSettings(SvgImportOutput.Viewbox, UseForeground: true));
        Assert.Contains(SvgImportXamlWriter.ForegroundBinding, bound.Xaml, StringComparison.Ordinal);
        var viewbox = (Viewbox)SvgImportPreviewLoader.Load(bound.Xaml, SvgImportOutput.Viewbox)(Brushes.Black);
        var host = new ContentControl { Foreground = Brushes.OrangeRed, Content = viewbox, Width = 32, Height = 32 };
        host.Measure(new System.Windows.Size(32, 32));
        host.Arrange(new System.Windows.Rect(0, 0, 32, 32));
        var path = FindPath(viewbox);
        // The ancestor binding resolves once the element is in the tree; give the dispatcher a moment, with a deadline.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!ReferenceEquals(path.Fill, Brushes.OrangeRed) && DateTime.UtcNow < deadline)
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Assert.Same(Brushes.OrangeRed, path.Fill);
    });

    private static System.Windows.Shapes.Path FindPath(System.Windows.DependencyObject root)
    {
        if (root is System.Windows.Shapes.Path path) return path;
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
            if (FindPath(child) is { } found) return found;
        return null!;
    }

    [Fact]
    public Task PreviewDrawsSixCellsOrShowsWhyItCannot() => OnDispatcherAsync(() =>
    {
        var preview = new SvgImportPreview { Output = SvgImportOutput.DrawingImage, Xaml = SvgImportConverter.Convert(Triangle, new SvgImportSettings()).Xaml };
        Assert.Null(preview.Problem);
        Assert.Equal(6, Assert.IsType<Grid>(preview.Child).Children.Count);
        preview.Output = SvgImportOutput.Viewbox; // the DrawingImage XAML holds no Viewbox
        Assert.NotNull(preview.Problem);
        Assert.IsType<TextBlock>(preview.Child);
        preview.Xaml = "";
        Assert.Null(preview.Child);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ConvertsAsTheSourceAndOptionsChange() => OnDispatcherAsync(async () =>
    {
        var (model, _, _, _) = Create();
        model.Source = Triangle;
        await model.LastConversion;
        Assert.StartsWith("<DrawingImage x:Key=\"Icon\">", model.Xaml, StringComparison.Ordinal);
        Assert.Equal("1 path", model.Summary);
        Assert.True(model.Outputs[2].IsAvailable);
        Assert.False(model.InsertAtCaretCommand.CanExecute(null)); // no XAML editor is open
        Assert.True(model.CopyCommand.CanExecute(null));

        model.SelectedOutput = model.Outputs[1];
        await model.LastConversion;
        Assert.StartsWith("<Viewbox>", model.Xaml, StringComparison.Ordinal);
        Assert.Equal(SvgImportOutput.Viewbox, model.XamlOutput);
        Assert.False(model.UsesKey);
        Assert.False(model.SaveAsDictionaryCommand.CanExecute(null));
        Assert.True(model.CanUseForeground);
        model.UseForeground = true;
        await model.LastConversion;
        Assert.Contains(SvgImportXamlWriter.ForegroundBinding, model.Xaml, StringComparison.Ordinal);

        model.SelectedOutput = model.Outputs[0];
        model.ResourceKey = "Bad key";
        await model.LastConversion;
        Assert.Equal("A resource key cannot hold spaces.", model.KeyProblem);
        Assert.Equal(model.KeyProblem, model.Error);
        Assert.Equal("", model.Xaml);
        Assert.False(model.CanUseForeground); // only the Viewbox form takes Foreground

        model.ResourceKey = "Arrow";
        model.Decimals = 0;
        model.Freeze = true;
        await model.LastConversion;
        Assert.StartsWith("<DrawingImage x:Key=\"Arrow\" xmlns:mc=", model.Xaml, StringComparison.Ordinal);

        model.Source = "<svg xmlns='http://www.w3.org/2000/svg'><rect width='1' height='1' stroke='red'/><text>x</text></svg>";
        await model.LastConversion;
        Assert.False(model.Outputs[2].IsAvailable);
        Assert.Contains("it has strokes", model.PathDataReason, StringComparison.Ordinal);
        Assert.Equal("1 rectangle; skipped: 1 text element", model.Summary);

        model.Source = "<svg><rect";
        await model.LastConversion;
        Assert.Contains("not well-formed", model.Error, StringComparison.Ordinal);
        Assert.Equal("", model.Xaml);
        model.Source = "  ";
        await model.LastConversion;
        Assert.Null(model.Error);
        Assert.False(model.IsConverting);
    });

    [Fact]
    public Task OpeningPrefillsFromAnSvgDocumentOrTheClipboard() => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        var (model, host, _, clipboard) = Create();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "arrow-left.svg"), Triangle);
        using var document = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        host.ActiveDocument = document;
        model.Open();
        await model.LastConversion;
        Assert.True(model.IsOpen);
        Assert.True(host.OverlayOpen);
        Assert.Equal(Triangle, model.Source);
        Assert.Equal("ArrowLeft", model.ResourceKey);
        Assert.StartsWith("From arrow-left.svg: ", model.Summary, StringComparison.Ordinal);
        model.CloseCommand.Execute(null);
        Assert.False(host.OverlayOpen);

        var (fresh, freshHost, _, freshClipboard) = Create();
        freshClipboard.ClipboardText = "not svg";
        fresh.Open();
        Assert.Equal("", fresh.Source);
        fresh.IsOpen = false;
        freshClipboard.ClipboardBusy = true;
        fresh.Open();
        Assert.Equal("", fresh.Source);
        fresh.IsOpen = false;
        freshClipboard.ClipboardBusy = false;
        freshClipboard.ClipboardText = "<?xml version='1.0'?>\n" + Triangle;
        fresh.Open();
        await fresh.LastConversion;
        Assert.Equal(freshClipboard.ClipboardText, fresh.Source);
        Assert.Equal("1 path", fresh.Summary[^6..]);
        Assert.Null(freshHost.ActiveDocument);
        Assert.Empty(clipboard.Copied);
    });

    [Fact]
    public Task InsertAtCaretIsOneUndoStepIndentedToTheCaretLine() => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        const string source = "<ResourceDictionary>\n    <!-- icons -->\n    \n</ResourceDictionary>\n";
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Icons.xaml"), source);
        using var document = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        var editor = new EditorSurface { ViewModel = document };
        var caret = source.IndexOf("    \n</", StringComparison.Ordinal) + 4;
        editor.CaretOffset = caret;
        document.ReportCaret(3, 5, caret);
        var (model, host, _, _) = Create();
        host.ActiveDocument = document;
        model.Open();
        model.Source = Triangle;
        await model.LastConversion;
        Assert.True(model.InsertAtCaretCommand.CanExecute(null));
        Assert.Equal("Insert into Icons.xaml at the caret", model.InsertTarget);

        model.InsertAtCaretCommand.Execute(null);

        var expected = SvgImportConverter.Indent(model.Xaml, "    ", "\n");
        Assert.Equal(source.Insert(caret, expected), state.Content.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Contains("\n      <DrawingImage.Drawing>", state.Content.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.False(model.IsOpen);
        Assert.Contains(host.Statuses, status => status.Contains("Icons.xaml", StringComparison.Ordinal));
        editor.Undo();
        Assert.Equal(source, state.Content.Replace("\r\n", "\n", StringComparison.Ordinal));
    });

    [Fact]
    public Task SaveAsResourceDictionaryWritesANewFileAndOpensIt() => OnDispatcherAsync(async () =>
    {
        var (model, host, files, clipboard) = Create();
        var folder = Path.Combine(Path.GetTempPath(), "svg import " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            model.Source = Triangle;
            model.ResourceKey = "Triangle";
            await model.LastConversion;
            var target = Path.Combine(folder, "Triangle Icons.xaml");
            files.SavePaths.Enqueue(target);
            await model.SaveAsDictionaryCommand.ExecuteAsync(null);
            Assert.Equal("Triangle.xaml", files.SuggestedNames.Single());
            var dictionary = XElement.Parse(await File.ReadAllTextAsync(target));
            Assert.Equal("DrawingImage", dictionary.Elements().Single().Name.LocalName);
            Assert.Equal([target], host.Opened);

            // Cancelling the dialog writes nothing.
            await model.SaveAsDictionaryCommand.ExecuteAsync(null);
            Assert.Single(Directory.GetFiles(folder));

            model.CopyCommand.Execute(null);
            Assert.Equal(model.Xaml, clipboard.Copied.Single());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public Task NothingIsSavedCopiedOrInsertedUntilAChangedFormHasConverted() => OnDispatcherAsync(async () =>
    {
        var (model, host, files, clipboard) = Create();
        var folder = Path.Combine(Path.GetTempPath(), "svg import " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            model.Source = Triangle;
            model.SelectedOutput = model.Outputs.Single(choice => choice.Kind == SvgImportOutput.Viewbox);
            await model.LastConversion;
            Assert.StartsWith("<Viewbox>", model.Xaml, StringComparison.Ordinal);
            Assert.False(model.SaveAsDictionaryCommand.CanExecute(null));

            // The conversion of the new form finishes on this thread, so until it is awaited the old Viewbox is still shown.
            model.SelectedOutput = model.Outputs.Single(choice => choice.Kind == SvgImportOutput.DrawingImage);
            model.ResourceKey = "Triangle";
            Assert.True(model.IsConverting);
            Assert.StartsWith("<Viewbox>", model.Xaml, StringComparison.Ordinal);
            Assert.False(model.SaveAsDictionaryCommand.CanExecute(null));
            Assert.False(model.CopyCommand.CanExecute(null));
            Assert.False(model.InsertAtCaretCommand.CanExecute(null));
            await model.SaveAsDictionaryCommand.ExecuteAsync(null);
            model.CopyCommand.Execute(null);
            Assert.Empty(files.SuggestedNames);
            Assert.Empty(clipboard.Copied);

            await model.LastConversion;
            Assert.False(model.IsConverting);
            Assert.True(model.SaveAsDictionaryCommand.CanExecute(null));
            var target = Path.Combine(folder, "Triangle.xaml");
            files.SavePaths.Enqueue(target);
            await model.SaveAsDictionaryCommand.ExecuteAsync(null);
            Assert.Equal("Triangle.xaml", files.SuggestedNames.Single());
            var resource = XElement.Parse(await File.ReadAllTextAsync(target)).Elements().Single();
            Assert.Equal("DrawingImage", resource.Name.LocalName);
            Assert.Equal("Triangle", (string?)resource.Attribute(XName.Get("Key", SvgImportConverter.XamlNamespace)));
            Assert.Equal([target], host.Opened);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public Task OpenFileReadsTheSvgAndRefusesOneTooLarge() => OnDispatcherAsync(async () =>
    {
        var (model, _, files, _) = Create();
        var folder = Path.Combine(Path.GetTempPath(), "svg import " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var small = Path.Combine(folder, "home icon.svg");
            await File.WriteAllTextAsync(small, Triangle);
            files.OpenPaths.Enqueue(small);
            await model.OpenFileCommand.ExecuteAsync(null);
            await model.LastConversion;
            Assert.Equal("HomeIcon", model.ResourceKey);
            Assert.Equal("1 path", model.Summary[^6..]);

            var large = Path.Combine(folder, "large.svg");
            await File.WriteAllTextAsync(large, new string(' ', SvgImportReader.MaxInputLength + 1));
            files.OpenPaths.Enqueue(large);
            await model.OpenFileCommand.ExecuteAsync(null);
            Assert.Contains("larger than 5 MB", model.Error, StringComparison.Ordinal);
            Assert.Equal(Triangle, model.Source);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    private static (SvgImportViewModel Model, Host Host, Files Files, FakeDesktop Clipboard) Create()
    {
        var host = new Host();
        var files = new Files();
        var clipboard = new FakeDesktop();
        return (new SvgImportViewModel(host, files, clipboard, new InlineDispatcher()) { ConvertDelay = TimeSpan.Zero }, host, files, clipboard);
    }

    private sealed class Host : ISvgImportHost
    {
        public EditorViewModel? ActiveDocument { get; set; }
        public List<string> Opened { get; } = [];
        public List<string> Statuses { get; } = [];
        public bool? OverlayOpen { get; private set; }

        public Task OpenDocumentAsync(string path)
        {
            Opened.Add(path);
            return Task.CompletedTask;
        }

        public void ShowStatus(string status) => Statuses.Add(status);
        public void SvgImportOverlayChanged(bool isOpen) => OverlayOpen = isOpen;
    }

    private sealed class Files : IFileDialogService
    {
        public Queue<string> OpenPaths { get; } = new();
        public Queue<string> SavePaths { get; } = new();
        public List<string?> SuggestedNames { get; } = [];
        public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null) => Task.FromResult(OpenPaths.TryDequeue(out var path) ? path : null);

        public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null)
        {
            SuggestedNames.Add(suggestedFileName);
            return Task.FromResult(SavePaths.TryDequeue(out var path) ? path : null);
        }

        public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);
    }

    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
