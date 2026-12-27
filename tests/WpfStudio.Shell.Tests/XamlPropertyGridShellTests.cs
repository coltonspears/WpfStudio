using WpfStudio.App.Features.XamlPropertyGrid;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf.XamlPropertyGrid;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Element properties (F4): opening on the caret's element, the typed editors writing one undo step each, Reset, moving and stale elements.</summary>
public sealed class XamlPropertyGridShellTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private static readonly string View =
        $"<Window {Ns}>\n"
        + "  <Grid>\n"
        + "    <Grid.RowDefinitions><RowDefinition/><RowDefinition/></Grid.RowDefinitions>\n"
        + "    <TextBlock Text=\"Title\"/>\n"
        + "    <Button x:Name=\"Ok\" Width=\"80\" Content=\"{Binding Label}\" Grid.Row=\"1\">\n"
        + "      <Button.Background><SolidColorBrush Color=\"Red\"/></Button.Background>\n"
        + "    </Button>\n"
        + "    <Border/>\n"
        + "  </Grid>\n"
        + "</Window>\n";

    /// <summary>Opens the view with the caret on <paramref name="marker"/> and counts the edits the editor applies as one undo step each.</summary>
    private static async Task<(EditorViewModel Editor, Func<int> Steps)> OpenAsync(ShellTestContext test, string marker, string text)
    {
        var path = await test.CreateFileAsync("Views/MainWindow.xaml", text);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        var steps = 0;
        // What the editor surface does: every call is one Document.RunUpdate, which is one undo step.
        editor.ApplyReplacementSteps = batches =>
        {
            steps++;
            var content = editor.State.Content;
            foreach (var batch in batches) content = WhitespaceCleanup.Apply(content, batch);
            editor.State.Content = content;
            return true;
        };
        editor.State.CaretOffset = text.IndexOf(marker, StringComparison.Ordinal) + 1;
        await test.Shell.OpenXamlPropertyGridCommand.ExecuteAsync(null);
        return (editor, () => steps);
    }

    private static XamlPropertyGridRowViewModel Row(ShellTestContext test, string name) => test.Shell.XamlPropertyGrid.Rows.Single(row => row.Name == name);

    private static async Task WaitForAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for " + what);
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task OpensOnTheCaretsElementWithSetPropertiesFirstAndTheCommandInThePalette()
    {
        await using var test = new ShellTestContext();
        await OpenAsync(test, "<Button", View);
        var grid = test.Shell.XamlPropertyGrid;

        Assert.True(grid.IsOpen);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal("Button · Ok", grid.Title);
        Assert.Equal("Set", Assert.IsType<XamlPropertyGridGroupHeader>(grid.Items[0]).Name);
        Assert.Equal(["Background", "Content", "Grid.Row", "Width"], grid.Rows.TakeWhile(row => row.IsSet).Select(row => row.Name));
        Assert.Contains(grid.Items.OfType<XamlPropertyGridGroupHeader>(), header => header.Name == "Layout");

        // Element syntax is read-only, a binding stays text, Grid.Row is bounded by the two rows, an enum is a dropdown.
        Assert.Equal("Element", Row(test, "Background").EditorTemplate);
        Assert.Equal("Markup", Row(test, "Content").EditorTemplate);
        Assert.True(Row(test, "Content").IsMarkup);
        Assert.Equal("Bounded", Row(test, "Grid.Row").EditorTemplate);
        Assert.Equal(1, Row(test, "Grid.Row").MaximumValue);
        Assert.Equal("Choice", Row(test, "HorizontalAlignment").EditorTemplate);
        Assert.Contains("Stretch", Row(test, "HorizontalAlignment").Choices);
        Assert.Equal("Boolean", Row(test, "IsDefault").EditorTemplate);
        Assert.Equal("Sides", Row(test, "Margin").EditorTemplate);
        Assert.Equal("Colour", Row(test, "Foreground").EditorTemplate);
        Assert.Equal("Font", Row(test, "FontFamily").EditorTemplate);
        Assert.True(Row(test, "Width").AllowsAuto);

        grid.Search = "align";
        Assert.All(grid.Items.OfType<XamlPropertyGridRowViewModel>(), row => Assert.Contains("align", row.Name, StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(grid.Items.OfType<XamlPropertyGridRowViewModel>());

        // Another overlay opened and closed over it (window shortcuts still work) leaves the native preview hidden.
        test.Shell.Palette.OpenCommands();
        test.Shell.Palette.CloseCommand.Execute(null);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        test.Shell.IsSettingsOpen = true;
        test.Shell.IsSettingsOpen = false;
        Assert.True(test.Shell.Designer.IsOverlayOpen);

        grid.CloseCommand.Execute(null);
        Assert.False(grid.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);

        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">element properties";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Element properties…" && entry.Category == "WPF");
    }

    [Fact]
    public async Task EachTypedEditorWritesItsValueAsOneUndoStep()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "<Button", View);

        Row(test, "HorizontalAlignment").SelectedChoice = "Center";
        Assert.Contains("Grid.Row=\"1\" HorizontalAlignment=\"Center\">", editor.State.Content);
        Assert.Equal(1, steps());

        Row(test, "IsDefault").CheckTrue = true;
        Assert.Contains("HorizontalAlignment=\"Center\" IsDefault=\"True\">", editor.State.Content);
        Assert.Equal(2, steps());
        Row(test, "IsDefault").CheckFalse = true;
        Assert.Contains("IsDefault=\"False\"", editor.State.Content);
        Assert.Equal(3, steps());

        var margin = Row(test, "Margin");
        margin.Side1 = "4";
        Assert.Contains("Margin=\"4\"", editor.State.Content);
        margin.FourSides = true;
        margin.Side2 = "2";
        Assert.Contains("Margin=\"4,2,4,4\"", editor.State.Content);
        // Left, top, right, bottom: equal opposite sides are written in the short form.
        margin.Side4 = "2";
        Assert.Contains("Margin=\"4,2\"", editor.State.Content);
        Assert.True(margin.FourSides);
        Assert.Equal(6, steps());

        Row(test, "Foreground").EditText = "#ff8800";
        Assert.Contains("Foreground=\"#FF8800\"", editor.State.Content);
        Assert.Equal(7, steps());
        Assert.NotNull(Row(test, "Foreground").Swatch);

        // Refused values write nothing and say why.
        Row(test, "Opacity").EditText = "half";
        Assert.NotEmpty(Row(test, "Opacity").Error);
        Row(test, "Foreground").EditText = "#12345";
        Assert.NotEmpty(Row(test, "Foreground").Error);
        Row(test, "Width").EditText = "NaN";
        Assert.Contains("Width=\"80\"", editor.State.Content);
        Assert.Equal(7, steps());

        Row(test, "Width").UseAutoCommand.Execute(null);
        Assert.Contains("Width=\"Auto\"", editor.State.Content);
        Row(test, "Grid.Row").IntegerValue = 0;
        Assert.Contains("Grid.Row=\"0\"", editor.State.Content);
        Assert.Equal(9, steps());
        Assert.Equal(test.Shell.XamlPropertyGrid.Element!.StartTag, editor.State.Content[test.Shell.XamlPropertyGrid.Element.Start..test.Shell.XamlPropertyGrid.Element.StartTagEnd]);
    }

    [Fact]
    public async Task ResetRemovesTheAttributeAndTheRowShowsItUnset()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "<Button", View);
        var width = Row(test, "Width");
        Assert.True(width.ResetCommand.CanExecute(null));

        width.ResetCommand.Execute(null);

        Assert.DoesNotContain("Width=", editor.State.Content);
        Assert.Contains("<Button x:Name=\"Ok\" Content=\"{Binding Label}\" Grid.Row=\"1\">", editor.State.Content);
        Assert.Equal(1, steps());
        Assert.False(width.IsSet);
        Assert.Equal("", width.EditText);
        Assert.False(width.ResetCommand.CanExecute(null));
        // A markup value becomes the typed editor once it is cleared.
        var content = Row(test, "Content");
        content.ResetCommand.Execute(null);
        Assert.Equal("Text", content.EditorTemplate);
    }

    [Fact]
    public async Task AFontFamilyThatIsNotInstalledStaysInTheListAndSaysWhatIsDrawnInstead()
    {
        const string missing = "No Such Font WpfStudio";
        await using var test = new ShellTestContext();
        var text = $"<Window {Ns}>\n  <TextBlock FontFamily=\"{missing}\" Text=\"Title\"/>\n</Window>\n";
        var (editor, steps) = await OpenAsync(test, "<TextBlock", text);
        var font = Row(test, "FontFamily");
        Assert.Equal("Font", font.EditorTemplate);
        Assert.Equal(missing, font.FontChoices[0]);
        await WaitForAsync(() => font.Fonts.Families.Count > 0 && font.FontNote.Length > 0, "the installed fonts");
        Assert.Equal(missing, font.FontChoices[0]);
        Assert.Equal(font.Fonts.Families.Count + 1, font.FontChoices.Count);
        Assert.StartsWith(missing + " is not installed", font.FontNote, StringComparison.Ordinal);
        Assert.Equal(0, steps());

        // Picking an installed family writes it; the list is then the installed families alone, with no note.
        var installed = font.Fonts.Families.First(name => name.All(c => char.IsAsciiLetterOrDigit(c) || c == ' '));
        font.SelectedFont = installed;
        Assert.Contains($"FontFamily=\"{installed}\"", editor.State.Content);
        Assert.Equal(1, steps());
        await WaitForAsync(() => Row(test, "FontFamily").Value == installed, "the written family");
        Assert.Same(font.Fonts.Families, Row(test, "FontFamily").FontChoices);
        Assert.Equal("", Row(test, "FontFamily").FontNote);

        // A binding or resource is the attribute's own business: no note.
        Row(test, "FontFamily").EditText = "{StaticResource HeadingFont}";
        await WaitForAsync(() => Row(test, "FontFamily").IsMarkup, "the resource reference");
        Assert.Equal("", Row(test, "FontFamily").FontNote);
    }

    [Fact]
    public async Task AProjectTypeIsListedByTheWorkerWhileItsFileIsAnOpenBuffer()
    {
        await using var test = new ShellTestContext();
        var project = await test.CreateFileAsync("Fixture.csproj", "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF></PropertyGroup></Project>");
        await test.CreateFileAsync("Gauge.cs", "namespace Demo; public class Gauge : System.Windows.Controls.Control { public double Level { get; set; } public string Caption { get; set; } = \"\"; }");
        var view = $"<Window {Ns} xmlns:local=\"clr-namespace:Demo\">\n  <local:Gauge Level=\"3\"/>\n</Window>\n";
        // Written before the load so the project owns it, and not again after: the source watcher would make a query running then stale.
        var path = await test.CreateFileAsync("Views/MainWindow.xaml", view);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        test.Shell.Workspace = await test.Workspace.LoadAsync(new(project));

        // Opening the view makes its text an open-buffer overlay; the worker's question carries a copy whose start tag is cut down.
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.CaretOffset = view.IndexOf("<local:Gauge", StringComparison.Ordinal) + 1;
        await test.Shell.OpenXamlPropertyGridCommand.ExecuteAsync(null);
        var grid = test.Shell.XamlPropertyGrid;

        Assert.True(test.Workspace.IsConnected);
        Assert.Equal(Path.GetFullPath(project), editor.XamlProjectPath);
        Assert.True(grid.IsOpen);
        Assert.Equal("", grid.Message);
        Assert.Equal("Properties from the project's types", grid.Detail);
        Assert.True(Row(test, "Level").IsSet);
        Assert.False(Row(test, "Caption").IsSet);
    }

    [Fact]
    public async Task ACaretOutsideAnyElementOpensNothingAndSaysWhy()
    {
        await using var test = new ShellTestContext();
        var text = "<!-- The main window. -->\n" + View;
        await OpenAsync(test, "main window", text);

        Assert.False(test.Shell.XamlPropertyGrid.IsOpen);
        Assert.Contains("caret", test.Shell.Status, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Element properties:", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ParentPreviousAndNextMoveTheEditorsCaret()
    {
        await using var test = new ShellTestContext();
        var (editor, _) = await OpenAsync(test, "<Button", View);
        var grid = test.Shell.XamlPropertyGrid;

        await grid.GoToNextCommand.ExecuteAsync(null);
        Assert.Equal("Border", grid.Element!.Name);
        Assert.Equal(View.IndexOf("<Border", StringComparison.Ordinal) + 1, editor.State.CaretOffset);
        Assert.False(grid.GoToNextCommand.CanExecute(null));

        await grid.GoToPreviousCommand.ExecuteAsync(null);
        Assert.Equal("Button", grid.Element!.Name);
        await grid.GoToPreviousCommand.ExecuteAsync(null);
        Assert.Equal("TextBlock", grid.Element!.Name);
        Assert.Equal(View.IndexOf("<TextBlock", StringComparison.Ordinal) + 1, editor.State.CaretOffset);

        await grid.GoToParentCommand.ExecuteAsync(null);
        Assert.Equal("Grid", grid.Element!.Name);
        Assert.Contains(grid.Rows, row => row.Name == "ShowGridLines");
        Assert.True(grid.IsOpen);
        Assert.Equal(View.IndexOf("<Grid>", StringComparison.Ordinal) + 1, editor.State.CaretOffset);
    }

    [Fact]
    public async Task AnElementChangedUnderneathIsReadAgainAndTheEditRefused()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "<Button", View);
        var grid = test.Shell.XamlPropertyGrid;

        // Typed in the editor meanwhile: the button moves and its start tag changes.
        var changed = View.Replace("<Button x:Name=\"Ok\" Width=\"80\"", "<Button x:Name=\"Ok\" Width=\"90\"", StringComparison.Ordinal).Replace("<Grid>", "<Grid Margin=\"8\">", StringComparison.Ordinal);
        editor.State.Content = changed;

        Row(test, "IsDefault").CheckTrue = true;

        Assert.Equal(changed, editor.State.Content);
        Assert.Equal(0, steps());
        Assert.Equal(XamlPropertyGridEdits.StaleMessage, grid.Message);
        await WaitForAsync(() => grid.Element?.Start == changed.IndexOf("<Button", StringComparison.Ordinal) && grid.Rows.Any(row => row.Name == "Width" && row.Value == "90"), "the element to be read again");

        // The element read again takes the edit.
        Row(test, "IsDefault").CheckTrue = true;
        Assert.Contains("Grid.Row=\"1\" IsDefault=\"True\">", editor.State.Content);
        Assert.Equal(1, steps());
        Assert.Equal("", grid.Message);
    }
}
