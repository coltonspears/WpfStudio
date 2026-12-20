using WpfStudio.App.Features.BindingBuilder;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Text;
using WpfStudio.Core.Xaml;

namespace WpfStudio.Shell.Tests;

/// <summary>Edit binding: opening on the attribute at the caret, the dropdowns, and Apply writing the shortest markup as one undo step.</summary>
public sealed class BindingBuilderShellTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static readonly string View =
        "<Window " + Ns + ">\n"
        + "  <Window.Resources>\n"
        + "    <BooleanToVisibilityConverter x:Key=\"BoolToVis\"/>\n"
        + "    <SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>\n"
        + "  </Window.Resources>\n"
        + "  <StackPanel>\n"
        + "    <TextBox x:Name=\"Input\" Text=\"{Binding Path=Name, Mode=TwoWay}\"/>\n"
        + "    <TextBlock Text=\"{Binding Text, ElementName=Input, IsAsync=True}\"/>\n"
        + "    <Border Visibility=\"Visible\"/>\n"
        + "  </StackPanel>\n"
        + "</Window>\n";

    /// <summary>Opens the view with the caret just after <paramref name="marker"/>'s first character and counts the edits applied as one undo step each.</summary>
    private static async Task<(EditorViewModel Editor, Func<int> Steps)> OpenAsync(ShellTestContext test, string marker, string? view = null)
    {
        view ??= View;
        var path = await test.CreateFileAsync("Views/MainWindow.xaml", view);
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
        editor.State.CaretOffset = view.IndexOf(marker, StringComparison.Ordinal) + 1;
        await test.Shell.EditBindingCommand.ExecuteAsync(null);
        return (editor, () => steps);
    }

    [Fact]
    public async Task OpensOnTheBindingAndDefaultModeWritesTheShortForm()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "Path=Name");
        var form = test.Shell.BindingBuilder;

        Assert.True(form.IsOpen);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal("TextBox.Text", form.Subtitle);
        Assert.Equal(BindingBuilderSourceKind.DataContext, form.SourceKind?.Value);
        Assert.Equal("Name", form.Path);
        Assert.Equal("TwoWay", form.Mode?.Value);
        Assert.Null(form.Modes[0].Value);
        Assert.StartsWith("(default", form.Modes[0].Label, StringComparison.Ordinal);
        Assert.Null(form.UpdateSourceTrigger?.Value);
        Assert.Equal("(none)", form.Converter?.Label);
        // The language worker is not running here: the path is typed, and the form says why there are no suggestions.
        Assert.Empty(form.PathSuggestions);
        Assert.Contains("Type the path", form.PathNote, StringComparison.Ordinal);
        Assert.Equal("Text=\"{Binding Name, Mode=TwoWay}\"", form.Preview);

        form.Mode = form.Modes[0];
        Assert.Equal("Text=\"{Binding Name}\"", form.Preview);
        Assert.True(form.ApplyCommand.CanExecute(null));
        form.ApplyCommand.Execute(null);

        Assert.Contains("<TextBox x:Name=\"Input\" Text=\"{Binding Name}\"/>", editor.State.Content, StringComparison.Ordinal);
        Assert.Equal(1, steps());
        Assert.False(form.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal(View.IndexOf("{Binding Path=Name", StringComparison.Ordinal) + 1, editor.State.CaretOffset);
        Assert.StartsWith("Edit binding:", test.Shell.Status, StringComparison.Ordinal);

        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">edit binding";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Edit binding…" && entry.Category == "WPF");
    }

    [Fact]
    public async Task AConverterChosenFromTheDropdownIsWrittenAsAStaticResource()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "Visible\"");
        var form = test.Shell.BindingBuilder;

        // A literal value starts a new binding, and the form says what Apply replaces.
        Assert.True(form.IsOpen);
        Assert.Equal("Border.Visibility", form.Subtitle);
        Assert.Equal("", form.Path);
        Assert.Contains("Apply replaces the current value, Visible.", form.Notes, StringComparison.Ordinal);
        // Converters are the converter resources in scope; the brush is neither a converter nor offered as a converter.
        Assert.Contains(form.Converters, choice => choice.Label == "BoolToVis");
        Assert.DoesNotContain(form.Converters, choice => choice.Label == "Accent");
        Assert.DoesNotContain(form.SourceResources, choice => choice.Value == "BoolToVis");

        form.Path = "IsBusy";
        form.Converter = form.Converters.Single(choice => choice.Label == "BoolToVis");
        Assert.Equal("Visibility=\"{Binding IsBusy, Converter={StaticResource BoolToVis}}\"", form.Preview);
        form.ApplyCommand.Execute(null);

        Assert.Contains("<Border Visibility=\"{Binding IsBusy, Converter={StaticResource BoolToVis}}\"/>", editor.State.Content, StringComparison.Ordinal);
        Assert.Equal(1, steps());
        Assert.False(form.IsOpen);
    }

    [Fact]
    public async Task ElementNameAndUnknownPartsAreReadAndKept()
    {
        await using var test = new ShellTestContext();
        var (editor, steps) = await OpenAsync(test, "Text, ElementName");
        var form = test.Shell.BindingBuilder;

        Assert.Equal(BindingBuilderSourceKind.ElementName, form.SourceKind?.Value);
        Assert.Contains("Input", form.ElementNames);
        Assert.Equal("Input", form.ElementName);
        Assert.Equal("Text", form.Path);
        Assert.Equal("Kept as written: IsAsync=True", form.Kept);

        // Back to the data context: the element name goes, the part the form does not edit stays.
        form.SourceKind = form.SourceKinds.Single(choice => choice.Value == BindingBuilderSourceKind.DataContext);
        form.StringFormat = "{0:N2}";
        Assert.Equal("Text=\"{Binding Text, StringFormat={}{0:N2}, IsAsync=True}\"", form.Preview);
        Assert.StartsWith("1,234.50", form.StringFormatSample, StringComparison.Ordinal);

        // Choosing the element-name source again without a name stops Apply and says what is missing.
        form.SourceKind = form.SourceKinds.Single(choice => choice.Value == BindingBuilderSourceKind.ElementName);
        form.ElementName = null;
        Assert.Equal("Choose the element to bind to.", form.Problem);
        Assert.False(form.ApplyCommand.CanExecute(null));

        // Cancel writes nothing.
        form.CancelCommand.Execute(null);
        Assert.False(form.IsOpen);
        Assert.Equal(View, editor.State.Content);
        Assert.Equal(0, steps());
    }

    [Fact]
    public async Task AnAttributeThatCannotHoldABindingOpensNothingAndSaysWhy()
    {
        await using var test = new ShellTestContext();
        await OpenAsync(test, "Input\" Text");

        Assert.False(test.Shell.BindingBuilder.IsOpen);
        Assert.Equal("Edit binding: x:Name is a XAML directive and cannot hold a binding.", test.Shell.Status);
    }

    [Fact]
    public async Task AFileThatPrefixesWpfsNamespaceGetsEveryExtensionWithThatPrefix()
    {
        await using var test = new ShellTestContext();
        var view = View.Replace("<Window " + Ns + ">", "<p:Window xmlns:p=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">", StringComparison.Ordinal)
            .Replace("</Window>", "</p:Window>", StringComparison.Ordinal).Replace("<Window.", "<p:Window.", StringComparison.Ordinal).Replace("</Window.", "</p:Window.", StringComparison.Ordinal)
            .Replace("<StackPanel>", "<p:StackPanel>", StringComparison.Ordinal).Replace("</StackPanel>", "</p:StackPanel>", StringComparison.Ordinal)
            .Replace("<BooleanToVisibilityConverter", "<p:BooleanToVisibilityConverter", StringComparison.Ordinal).Replace("<SolidColorBrush", "<p:SolidColorBrush", StringComparison.Ordinal)
            .Replace("<TextBox ", "<p:TextBox ", StringComparison.Ordinal).Replace("<TextBlock ", "<p:TextBlock ", StringComparison.Ordinal).Replace("<Border ", "<p:Border ", StringComparison.Ordinal);
        var (editor, _) = await OpenAsync(test, "Visible\"", view);
        var form = test.Shell.BindingBuilder;

        Assert.True(form.IsOpen);
        form.Path = "IsBusy";
        form.Converter = form.Converters.Single(choice => choice.Label == "BoolToVis");
        Assert.Equal("Visibility=\"{p:Binding IsBusy, Converter={p:StaticResource BoolToVis}}\"", form.Preview);

        form.Converter = form.Converters[0];
        form.SourceKind = form.SourceKinds.Single(choice => choice.Value == BindingBuilderSourceKind.Relative);
        form.RelativeMode = form.RelativeModes.Single(choice => choice.Value == BindingBuilderRelativeMode.Self);
        Assert.Equal("Visibility=\"{p:Binding IsBusy, RelativeSource={p:RelativeSource Self}}\"", form.Preview);
        form.ApplyCommand.Execute(null);
        Assert.Contains("<p:Border Visibility=\"{p:Binding IsBusy, RelativeSource={p:RelativeSource Self}}\"/>", editor.State.Content, StringComparison.Ordinal);
    }
}
