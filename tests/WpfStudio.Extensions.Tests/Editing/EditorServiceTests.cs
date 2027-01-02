using System.Windows.Controls;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Editing.Defaults;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Small services that extensions for the editor ask for.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class EditorServiceTests(UiThread ui)
{
    [Fact]
    public Task EveryStandardKindOfWordIsDefined() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var words = Service<IStandardClassificationService>(host);

        var kinds = typeof(IStandardClassificationService)
            .GetProperties()
            .Select(property => property.GetValue(words))
            .ToList();

        Assert.Equal(PredefinedClassificationTypeNames.Keyword, words.Keyword.Classification);
        Assert.All(kinds, Assert.NotNull);
    });

    [Fact]
    public Task ErrorsThatAnExtensionMarksAreShown() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one two");
        var view = shown.View;
        var errors = Service<IErrorProviderFactory>(shown.Host).GetErrorTagger(view.TextBuffer);

        errors.CreateTagSpan(view.TextSnapshot.CreateTrackingSpan(4, 3, SpanTrackingMode.EdgeExclusive), new ErrorTag("syntax error", "There is no two."));

        var tags = Service<IViewTagAggregatorFactoryService>(shown.Host)
            .CreateTagAggregator<IErrorTag>(view)
            .GetTags(new SnapshotSpan(view.TextSnapshot, 0, 7));
        Assert.Equal("There is no two.", Assert.Single(tags).Tag.ToolTipContent);
    });

    [Fact]
    public Task MarksBelongToTheText() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var buffer = Service<ITextBufferFactoryService>(host).CreateTextBuffer();
        var markers = Service<ITextMarkerProviderFactory>(host);

        Assert.Same(markers.GetTextMarkerTagger(buffer), markers.GetTextMarkerTagger(buffer));
    });

    [Fact]
    public Task IndentationIsThatOfTheEditor() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one");
        shown.Editor.Options.ConvertTabsToSpaces = true;
        shown.Editor.Options.IndentationSize = 3;

        Service<IIndentationManagerService>(shown.Host).GetIndentation(shown.View.TextBuffer, explicitFormat: false, out var usesSpaces, out var tab, out var indentation);

        Assert.Equal((true, 3, 3), (usesSpaces, tab, indentation));
    });

    [Fact]
    public Task TextKnowsItsFileInTheOlderForm() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one");

        shown.View.TextBuffer.Properties.TryGetProperty(typeof(IVsTextBuffer), out IVsTextBuffer older);

        Assert.IsAssignableFrom<IPersistFileFormat>(older).GetCurFile(out var path, out _);
        Assert.Equal(shown.Document.Path, path);
    });

    [Fact]
    public Task IndentationWithoutAnEditorIsThatOfTheOptions() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var buffer = Service<ITextBufferFactoryService>(host).CreateTextBuffer();
        Service<IEditorOptionsFactoryService>(host).GetOptions(buffer).SetOptionValue(DefaultOptions.IndentSizeOptionId, 7);

        Assert.Equal(7, Service<IIndentationManagerService>(host).GetIndentSize(buffer, explicitFormat: false));
    });

    [Fact]
    public Task OptionsWithoutAnEffectCanBeReadAndSet() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one");
        var options = ((ITextView)shown.View).Options;

        options.SetOptionValue(DefaultTextViewHostOptions.ShowErrorsOptionId, true);

        Assert.True(options.GetOptionValue(DefaultTextViewHostOptions.ShowErrorsOptionId));
        Assert.All(PlainOptions.All, option => Assert.NotNull(options.GetOptionValue(option.Name)));
    });

    [Fact]
    public Task ElementThatIsSomewhereElseIsNotKept() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one", typeof(TodoBoxes));
        var layer = TodoBoxes.LayerOf(shown.View);
        var button = new Button();
        _ = new StackPanel
        {
            Children = { button }
        };

        Assert.Throws<InvalidOperationException>(() => layer.AddAdornment(AdornmentPositioningBehavior.OwnerControlled, null, null, button, null));

        Assert.True(layer.IsEmpty);
    });

    [Theory]
    [InlineData(StandardGlyphGroup.GlyphGroupClass, "Class")]
    [InlineData(StandardGlyphGroup.GlyphGroupEnumMember, "EnumerationItem")]
    [InlineData(StandardGlyphGroup.GlyphKeyword, "IntellisenseKeyword")]
    [InlineData(StandardGlyphGroup.GlyphGroupMethod, "Method")]
    public void OlderPictureHasANameOfToday(StandardGlyphGroup group, string name)
    {
        Assert.Equal(name, StandardGlyphs.NameOf(group));
        Assert.NotEmpty(KnownImages.GlyphOf(name));
    }

    private static T Service<T>(RunningHost host)
        where T : class => host.Get<ExtensionComposition>().GetService<T>();
}
