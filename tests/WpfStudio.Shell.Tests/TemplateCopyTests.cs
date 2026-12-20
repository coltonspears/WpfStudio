using System.Windows.Controls;
using System.Xml.Linq;
using WpfStudio.App.Features.TemplateCopy;
using WpfStudio.Core.Xaml.TemplateCopy;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Edit a copy of a template or style: WPF's own theme supplies it on a thread of its own, the overlay refuses a key the
/// dictionary already holds, and the review applies the resource and the element's reference as one change.
/// </summary>
public sealed class TemplateCopyTests
{
    private const string View = """
        <Window x:Class="Demo.View" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Grid>
            <Button Content="OK" />
          </Grid>
        </Window>
        """;

    [Fact]
    public async Task TheButtonTemplateIsReadFromTheThemeOnAThreadOfItsOwn()
    {
        var caller = Thread.CurrentThread;
        Thread? reader = null;
        var apartment = ApartmentState.Unknown;
        // Read on the thread itself while it runs: a thread that has ended throws when asked for its apartment.
        TemplateCopyExtractor.ThreadStarted = thread =>
        {
            reader = thread;
            apartment = thread.GetApartmentState();
        };
        TemplateCopyExtraction extraction;
        try
        {
            extraction = await TemplateCopyExtractor.ExtractAsync(typeof(Button), TemplateCopyThemes.Default, TemplateCopyKind.Template);
        }
        finally
        {
            TemplateCopyExtractor.ThreadStarted = null;
        }
        Assert.NotNull(reader);
        Assert.NotSame(caller, reader);
        Assert.Equal(ApartmentState.STA, apartment);
        Assert.True(reader.Join(TimeSpan.FromSeconds(30)), "The reading thread did not end.");

        Assert.Null(extraction.Error);
        var root = XElement.Parse(extraction.Xaml!);
        // The content depends on the runtime's theme files; that a template for a button came back does not.
        Assert.Equal("ControlTemplate", root.Name.LocalName);
        Assert.False(string.IsNullOrWhiteSpace((string?)root.Attribute("TargetType")));

        var style = await TemplateCopyExtractor.ExtractAsync(typeof(ComboBox), TemplateCopyThemes.Default, TemplateCopyKind.Style);
        Assert.Null(style.Error);
        Assert.Equal("Style", XElement.Parse(style.Xaml!).Name.LocalName);
    }

    [Fact]
    public void OnlyWpfsOwnControlsAreOffered()
    {
        Assert.Equal(typeof(Button), TemplateCopyExtractor.ControlType(TemplateCopyTarget.Find(View, View.IndexOf("<Button", StringComparison.Ordinal) + 1)!));
        Assert.Null(TemplateCopyExtractor.ControlType(TemplateCopyTarget.Find(View, View.IndexOf("<Grid", StringComparison.Ordinal) + 1)!));
        var custom = TemplateCopyTarget.Find("<l:Card xmlns:l=\"clr-namespace:Demo\" />", 2)!;
        Assert.Null(TemplateCopyExtractor.ControlType(custom));
        Assert.Contains("your project or a package", TemplateCopyExtractor.WhyNot(custom));
    }

    [Fact]
    public void ADuplicateKeyIsRefusedAndAStyleForEveryControlNeedsADictionaryAboveIt()
    {
        var element = TemplateCopyTarget.Find(View, View.IndexOf("<Button", StringComparison.Ordinal) + 1)!;
        var form = new TemplateCopyViewModel(_ => Task.FromResult<string?>(null));
        TemplateCopyDestination here = new(TemplateCopyDestinationKind.Element, "This element (<Button>)", []);
        TemplateCopyDestination file = new(TemplateCopyDestinationKind.Root, "This file (View.xaml)", ["ButtonTemplate1", "ButtonStyle1", "{x:Type Button}"]);
        form.Open(null, new("View.xaml", View, 1), element, typeof(Button), TemplateCopyKind.Template, [here, file]);

        Assert.True(form.IsOpen);
        Assert.Same(file, form.Destination);
        Assert.Equal("ButtonTemplate2", form.Key);
        Assert.True(form.ApplyCommand.CanExecute(null));
        form.Key = "ButtonTemplate1";
        Assert.Equal("This file (View.xaml) already has a resource 'ButtonTemplate1'.", form.KeyProblem);
        Assert.False(form.ApplyCommand.CanExecute(null));
        form.Destination = here;
        Assert.Null(form.KeyProblem);
        Assert.Contains("DynamicResource", form.Notes);

        form.Open(null, new("View.xaml", View, 1), element, typeof(Button), TemplateCopyKind.Style, [here, file]);
        Assert.Equal("ButtonStyle2", form.Key);
        form.IsImplicit = true;
        Assert.NotNull(form.KeyProblem);
        form.Destination = here;
        Assert.False(form.CanBeImplicit);
        Assert.True(form.HasKey);
        Assert.Null(form.KeyProblem);
    }

    [Fact]
    public async Task TheCopyAndTheButtonsTemplateAreOneReviewedChangeAndOneUndo()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("View.xaml", View);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        string before = editor.State.Content;

        await test.Shell.OpenTemplateCopyAsync(editor, TemplateCopyKind.Template, before.IndexOf("<Button", StringComparison.Ordinal) + 2);
        var form = test.Shell.TemplateCopy;
        Assert.True(form.IsOpen, test.Shell.Status);
        Assert.Equal(TemplateCopyDestinationKind.Root, form.Destination!.Kind);
        Assert.Equal("ButtonTemplate1", form.Key);

        Task apply = form.ApplyCommand.ExecuteAsync(null);
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            while (!test.Shell.IsPreviewOpen && !apply.IsCompleted) await Task.Delay(10, timeout.Token);
        Assert.True(test.Shell.IsPreviewOpen, form.Error + " " + test.Shell.Status);
        Assert.False(form.IsOpen);
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await apply;

        string after = editor.State.Content;
        Assert.Contains("<Window.Resources>", after);
        Assert.Contains("<ControlTemplate x:Key=\"ButtonTemplate1\" TargetType=\"{x:Type Button}\">", after);
        Assert.Contains("<Button Content=\"OK\" Template=\"{StaticResource ButtonTemplate1}\" />", after);
        Assert.True(after.IndexOf("<Window.Resources>", StringComparison.Ordinal) < after.IndexOf("<Grid>", StringComparison.Ordinal));
        Assert.Contains("Applied", test.Shell.Status);

        await test.Shell.UndoWorkspaceEditCommand.ExecuteAsync(null);
        Assert.Equal(before, editor.State.Content);
    }

    [Fact]
    public async Task ChoicesChangedWhileTheThemeIsReadDoNotReachTheReview()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("View.xaml", View);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        await test.Shell.OpenTemplateCopyAsync(editor, TemplateCopyKind.Template, editor.State.Content.IndexOf("<Button", StringComparison.Ordinal) + 2);
        var form = test.Shell.TemplateCopy;
        Assert.Equal(TemplateCopyDestinationKind.Root, form.Destination!.Kind);

        // The read runs on a thread of its own, so the command is still waiting for it when it returns here.
        Task apply = form.ApplyCommand.ExecuteAsync(null);
        Assert.True(form.IsBusy);
        Assert.False(form.CanChoose);
        form.Key = "Changed";
        form.Destination = form.Destinations.Single(destination => destination.Kind == TemplateCopyDestinationKind.Element);
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            while (!test.Shell.IsPreviewOpen && !apply.IsCompleted) await Task.Delay(10, timeout.Token);
        Assert.True(test.Shell.IsPreviewOpen, form.Error + " " + test.Shell.Status);
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await apply;

        string after = editor.State.Content;
        Assert.Contains("<Window.Resources>", after);
        Assert.Contains("Template=\"{StaticResource ButtonTemplate1}\"", after);
        Assert.DoesNotContain("Changed", after);
        Assert.DoesNotContain("<Button.Resources>", after);
    }

    [Fact]
    public async Task AGridHasNoTemplateAndTheStatusSaysWhy()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("View.xaml", View);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        await test.Shell.OpenTemplateCopyAsync(editor, TemplateCopyKind.Template, editor.State.Content.IndexOf("<Grid", StringComparison.Ordinal) + 1);
        Assert.False(test.Shell.TemplateCopy.IsOpen);
        Assert.Contains("has no template", test.Shell.Status);
    }
}
