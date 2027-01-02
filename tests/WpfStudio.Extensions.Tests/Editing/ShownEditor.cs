using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ICSharpCode.AvalonEdit;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Editing;
using WpfStudio.Extensions.Host.Editing.Adapters;
using WpfStudio.Extensions.Host.Editing.Sessions;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// An editor of a fixed size into which the extensions of a test have been let.
/// </summary>
internal sealed class ShownEditor : IAsyncDisposable
{
    private readonly OpenEditor _attached;

    private ShownEditor(RunningHost host, string text, string file = "Sample.cs")
    {
        Host = host;
        Editor = new TextEditor { Text = text, FontSize = 12 };
        Panel = new DockPanel { Width = 600, Height = 400 };
        Panel.Children.Add(Editor);
        Document = new EditedDocument(host.Workspace.PathOf("App", file), Editor);
        host.Workspace.Open(Document);
        Arrange();
        _attached = Assert.IsType<OpenEditor>(host.Get<IEditorExtensions>().Attach(new EditorSite(Editor, Document, Panel)));
    }

    /// <summary>
    /// Everything around it.
    /// </summary>
    public RunningHost Host { get; }

    /// <summary>
    /// The editor.
    /// </summary>
    public TextEditor Editor { get; }

    /// <summary>
    /// The panel around it.
    /// </summary>
    public DockPanel Panel { get; }

    /// <summary>
    /// The file.
    /// </summary>
    public EditedDocument Document { get; }

    /// <summary>
    /// What extensions have to do with the editor. Null until they do.
    /// </summary>
    public ViewSession? Session => _attached.Session;

    /// <summary>
    /// The editor in its older form.
    /// </summary>
    public TextViewAdapter Older => Session?.Older ?? throw new InvalidOperationException(string.Join(Environment.NewLine, Troubles.Select(trouble => trouble.Error)));

    /// <summary>
    /// The editor as extensions see it.
    /// </summary>
    public EditorView View => Older.View ?? throw new InvalidOperationException("The editor isn't open.");

    /// <summary>
    /// The editor with what is at its edges.
    /// </summary>
    public IWpfTextViewHost Edges => View.Properties.GetProperty<IWpfTextViewHost>(typeof(IWpfTextViewHost));

    /// <summary>
    /// Shows a text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="parts">The parts of the test's extension.</param>
    public static Task<ShownEditor> ShowAsync(string text, params Type[] parts) => ShowFileAsync("Sample.cs", text, parts);

    /// <summary>
    /// Shows a file.
    /// </summary>
    /// <param name="file">The file's name.</param>
    /// <param name="text">Its text.</param>
    /// <param name="parts">The parts of the test's extension.</param>
    public static async Task<ShownEditor> ShowFileAsync(string file, string text, params Type[] parts)
    {
        var shown = new ShownEditor(await RunningHost.StartAsync(parts), text, file);

        // The parts of a test aren't those of an installed extension, so the editor is asked for instead.
        _ = shown.Host.Get<EditorExtensions>().Of(shown.Document.Path);
        shown.Arrange();

        return shown;
    }

    /// <summary>
    /// Shows a text that no extension has to do with yet.
    /// </summary>
    /// <param name="text">The text.</param>
    public static async Task<ShownEditor> ShowQuietAsync(string text) => new(await RunningHost.StartAsync(), text);

    /// <summary>
    /// Waits until extensions have come to the editor by themselves.
    /// </summary>
    public async Task WaitForSessionAsync()
    {
        for (var turn = 0; turn < 500 && Session is null; turn++)
        {
            await Task.Delay(20);
        }

        Arrange();
    }

    /// <summary>
    /// Lays the editor out as the window would do by itself.
    /// </summary>
    public void Arrange()
    {
        Editor.TextArea.TextView.InvalidateMeasure();
        Panel.Measure(new Size(600, 400));
        Panel.Arrange(new Rect(0, 0, 600, 400));
        Panel.UpdateLayout();
    }

    /// <summary>
    /// Types as the keyboard would.
    /// </summary>
    /// <param name="text">The characters.</param>
    public void Type(string text)
    {
        Editor.TextArea.Type(text);
        Arrange();
    }

    /// <summary>
    /// Runs a command as its key would.
    /// </summary>
    /// <param name="command">The command.</param>
    public void Run(RoutedCommand command)
    {
        command.Execute(null, Editor.TextArea);
        Arrange();
    }

    /// <summary>
    /// The colors on the screen in a part of the text.
    /// </summary>
    /// <param name="place">The part.</param>
    public IReadOnlySet<Color> ColorsIn(Rect place)
    {
        var image = new RenderTargetBitmap(600, 400, 96, 96, PixelFormats.Pbgra32);
        image.Render(Editor.TextArea.TextView);
        var area = new Int32Rect((int)place.X, (int)place.Y, (int)Math.Ceiling(place.Width), (int)Math.Ceiling(place.Height) + 1);
        var pixels = new byte[area.Width * area.Height * 4];
        image.CopyPixels(area, pixels, area.Width * 4, 0);

        return pixels
            .Chunk(4)
            .Select(pixel => Color.FromRgb(pixel[2], pixel[1], pixel[0]))
            .ToHashSet();
    }

    /// <summary>
    /// What went wrong in extensions.
    /// </summary>
    public IReadOnlyList<ExtensionTroubleMessage> Troubles => Host.Troubles;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _attached.Dispose();
        await Host.DisposeAsync();
    }
}
