using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.XamlColours;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text.XamlColours;
using WpfStudio.Core.Wpf;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Colour swatches and the colour picker, through a real XAML editor in a window off screen.</summary>
public sealed class XamlColourEditorTests
{
    private const string Theme = "<ResourceDictionary><SolidColorBrush x:Key=\"AccentBrush\" Color=\"#FF2D7DD2\"/></ResourceDictionary>";

    private static WpfIndexSnapshot Index()
    {
        string path = Path.Combine(Path.GetTempPath(), "Theme.xaml");
        return new WpfIndexSnapshot([], [new ResourceDeclaration("AccentBrush", path, 1, Theme.IndexOf("AccentBrush", StringComparison.Ordinal), "AccentBrush".Length, "Theme")], [], [],
            new Dictionary<string, string> { [path] = Theme });
    }

    private static Task WithEditorAsync(string source, Func<EditorSurface, EditorViewModel, XamlColourAdorner, Task> test) => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "View.xaml"), source);
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService { Index = Index() }, new InlineDispatcher(), _ => { }) { Preferences = new EditorPreferences(new FontCatalog()) };
        var editor = new EditorSurface { ViewModel = model };
        var window = new Window { Content = editor, Width = 640, Height = 400, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -4000, Top = -4000 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var adorner = XamlColourAdorner.Of(editor);
            Assert.NotNull(adorner);
            await test(editor, model, adorner);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Waits, with a deadline, for the scan that runs after the editor shows the text.</summary>
    private static async Task<IReadOnlyList<XamlColourAdorner.Swatch>> SwatchesAsync(XamlColourAdorner adorner, int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (adorner.Swatches.Count < count && DateTime.UtcNow < deadline) await Task.Delay(20);
        return adorner.Swatches;
    }

    [Fact]
    public Task ALiteralAndAResolvableResourceEachGetASwatchOfTheirColour() => WithEditorAsync(
        "<Grid>\n  <Border Background=\"#FF0000\" BorderBrush=\"{StaticResource AccentBrush}\" Margin=\"{StaticResource Gap}\"/>\n</Grid>", async (editor, _, adorner) =>
    {
        var swatches = await SwatchesAsync(adorner, 2);
        Assert.Equal(2, swatches.Count);
        Assert.Equal(editor.Text.IndexOf("#FF0000", StringComparison.Ordinal), swatches[0].Start);
        Assert.Equal(new XamlColour(255, 255, 0, 0), swatches[0].Colour);
        Assert.Null(swatches[0].Resolution);
        Assert.Equal(editor.Text.IndexOf("{StaticResource AccentBrush}", StringComparison.Ordinal), swatches[1].Start);
        Assert.Equal(new XamlColour(255, 0x2D, 0x7D, 0xD2), swatches[1].Colour);
        Assert.Equal("AccentBrush", swatches[1].Resolution?.Key);
        editor.UpdateLayout();
        var drawn = editor.TextArea.TextView.VisualLines.SelectMany(line => line.Elements).OfType<InlineObjectElement>()
            .Select(element => element.Element).OfType<System.Windows.Controls.Border>().Select(chip => ((SolidColorBrush)chip.Background).Color).ToList();
        Assert.Equal([Color.FromRgb(255, 0, 0), Color.FromRgb(0x2D, 0x7D, 0xD2)], drawn);
    });

    [Fact]
    public Task AnAcceptedPickIsOneUndoStepInTheOriginalsForm() => WithEditorAsync("<Border Background=\"#f00\"/>", async (editor, model, adorner) =>
    {
        var swatch = Assert.Single(await SwatchesAsync(adorner, 1));
        var picker = adorner.Open(swatch.Token, swatch.Start);
        Assert.NotNull(picker);
        picker.Model.SetColour(new XamlColour(255, 0, 255, 0));
        picker.Model.SetAlpha(255);
        adorner.ClosePicker(accept: true);
        Assert.Equal("<Border Background=\"#0f0\"/>", editor.Text);
        Assert.Equal(editor.Text, model.State.Content);
        editor.Undo();
        Assert.Equal("<Border Background=\"#f00\"/>", editor.Text);
        Assert.False(editor.CanUndo);
    });

    [Fact]
    public Task EscapeLeavesTheTextAsItWas() => WithEditorAsync("<Border Background=\"Red\"/>", async (editor, _, adorner) =>
    {
        var swatch = Assert.Single(await SwatchesAsync(adorner, 1));
        var picker = adorner.Open(swatch.Token, swatch.Start)!;
        picker.Model.Hex = "#123456";
        Assert.Equal(new XamlColour(255, 0x12, 0x34, 0x56), picker.Model.Colour);
        adorner.ClosePicker(accept: false);
        Assert.Null(adorner.OpenPicker);
        Assert.Equal("<Border Background=\"Red\"/>", editor.Text);
        Assert.False(editor.CanUndo);
    });

    [Fact]
    public Task PickColourOpensThePickerForTheLiteralAtTheCaret() => WithEditorAsync("<Border Background=\"Red\" BorderBrush=\"{StaticResource AccentBrush}\"/>", async (editor, model, adorner) =>
    {
        editor.CaretOffset = editor.Text.IndexOf("Red", StringComparison.Ordinal) + 1;
        await adorner.PickAtCaretAsync();
        Assert.Equal("Red", adorner.OpenPicker?.Model.Token.Text);
        adorner.ClosePicker(accept: false);
        editor.CaretOffset = editor.Text.IndexOf("AccentBrush", StringComparison.Ordinal) + 1;
        await adorner.PickAtCaretAsync();
        Assert.Null(adorner.OpenPicker);
        Assert.Contains("resource", model.LanguageStatus, StringComparison.Ordinal);
    });

    [Fact]
    public void ThePickerNeverTakesInvalidHexAndWritesNamedColoursAsHex()
    {
        var token = XamlColourScanner.At("<Border Background=\"Red\"/>", 20)!;
        var model = new XamlColourPickerModel(token);
        Assert.Null(model.Replacement(""));
        model.Hex = "#12";
        Assert.False(model.HexIsValid);
        Assert.Equal(new XamlColour(255, 255, 0, 0), model.Colour);
        model.Hex = "#8000FF00";
        Assert.True(model.HexIsValid);
        Assert.Equal("#8000FF00", model.Replacement(""));
        model.Alpha = 255;
        Assert.Equal("#00FF00", model.Replacement(""));
        Assert.Equal(0d, model.Red);
    }

    [Fact]
    public void UseResourceOffersKeysOfTheRightKindAndFollowsTheFile()
    {
        var token = XamlColourScanner.At("<Border Background=\"#000\"/>", 20)!;
        var model = new XamlColourPickerModel(token);
        var accent = new XamlColour(255, 0x2D, 0x7D, 0xD2);
        model.SetResources(new Dictionary<XamlColour, IReadOnlyList<string>> { [accent] = ["AccentBrush"] }, []);
        Assert.False(model.CanUseResource);
        model.SetColour(accent);
        Assert.True(model.CanUseResource);
        Assert.Equal("AccentBrush", model.SelectedKey);
        Assert.Equal("#2D7DD2", model.Replacement(""));
        model.UseResource = true;
        Assert.Equal("{StaticResource AccentBrush}", model.Replacement("<Border Background=\"#000\"/>"));
        Assert.Equal("{DynamicResource AccentBrush}", model.Replacement("<Grid Background=\"{DynamicResource AccentBrush}\"/>"));
        var content = XamlColourScanner.At("<Color>#000</Color>", 8)!;
        var element = new XamlColourPickerModel(content);
        element.SetResources(new Dictionary<XamlColour, IReadOnlyList<string>> { [accent] = ["AccentColor"] }, []);
        element.SetColour(accent);
        Assert.False(element.CanUseResource); // Element text cannot hold a markup extension.
    }

    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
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
