using System.Windows.Media;
using ICSharpCode.AvalonEdit.Highlighting;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Editing.Words;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

[Collection(HostCollection.Name)]
public sealed class CodeWordsTests(UiThread ui)
{
    [Theory]
    [InlineData("Comment", "comment")]
    [InlineData("SyntaxComment", "comment")]
    [InlineData("KnownDocTags", "comment")]
    [InlineData("String", "string")]
    [InlineData("StringInterpolation", null)]
    [InlineData("Char", "character")]
    [InlineData("ValueTypeKeywords", "keyword")]
    [InlineData("OperatorKeywords", "keyword")]
    [InlineData("ParameterModifiers", "keyword")]
    [InlineData("Operators", "operator")]
    [InlineData("CurlyBraces", "punctuation")]
    [InlineData("AttributeValue", "markup attribute value")]
    [InlineData("AttributeName", "markup attribute")]
    [InlineData("XmlTag", "markup node")]
    [InlineData("MethodCall", "method name")]
    [InlineData("Selector", null)]
    [InlineData(null, null)]
    public void OfNameOfColorGivesTheKindOfWord(string? color, string? kind) => Assert.Equal(kind, WordKinds.Of(color));

    [Theory]
    [InlineData("a => b", 3, true)]
    [InlineData("a >= b", 2, true)]
    [InlineData("a < b", 2, true)]
    [InlineData("a << 2", 3, true)]
    [InlineData("p->x", 2, true)]
    [InlineData("a && b", 2, true)]
    [InlineData("List<int> a", 4, false)]
    [InlineData("List<List<int>> a", 14, false)]
    [InlineData("F(a);", 1, false)]
    [InlineData("F(a);", 4, false)]
    public void IsOperatorTellsSignsApart(string line, int index, bool isOperator) => Assert.Equal(isOperator, Signs.IsOperator(line, index));

    [Fact]
    public Task ExtensionsHearWhatEachPartOfTheCodeIs() => ui.RunAsync(async () =>
    {
        await using var shown = await ShowCodeAsync("int a = F(\"b (\"); // c (");

        Assert.Equal(
            ["keyword: int", "method name: F", "punctuation: (", "string: \"b (\"", "punctuation: );", "comment: // c ("],
            WordsOf(shown));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task WordsFollowWhatIsTypedAboveThem() => ui.RunAsync(async () =>
    {
        await using var shown = await ShowCodeAsync("a\nint b;\nint c;");
        using var tags = TagsOf(shown);
        var changed = new List<int>();
        tags.TagsChanged += (_, e) => changed.AddRange(e.Span.GetSpans(shown.View.TextSnapshot).Select(span => span.Start.GetContainingLine().LineNumber));
        _ = WordsOf(shown);

        shown.Editor.Document.Insert(1, " /*");

        Assert.Equal(["comment: /*", "comment: int b;", "comment: int c;"], WordsOf(shown));
        for (var turn = 0; turn < 500 && changed.Count == 0; turn++)
        {
            await Task.Delay(20);
        }

        Assert.Contains(1, changed);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task EditorKeepsItsOwnColors() => ui.RunAsync(async () =>
    {
        await using var shown = await ShowCodeAsync("// the sky", typeof(BlueWords), typeof(BlueFormat));
        var comment = shown.Editor.SyntaxHighlighting.GetNamedColor("Comment").Foreground.GetColor(null);

        var line = shown.Editor.TextArea.TextView.GetOrConstructVisualLine(shown.Editor.Document.Lines[0]);

        var colors = line.Elements.Select(element => Assert.IsType<SolidColorBrush>(element.TextRunProperties.ForegroundBrush).Color);
        Assert.Equal<Color?>([comment, Colors.DodgerBlue], colors.Distinct().Select(color => (Color?)color));
        Assert.Empty(shown.Troubles);
    });

    private static async Task<ShownEditor> ShowCodeAsync(string text, params Type[] parts)
    {
        var shown = await ShownEditor.ShowAsync(text, parts);
        shown.Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("C#");
        shown.Arrange();

        return shown;
    }

    private static ITagAggregator<IClassificationTag> TagsOf(ShownEditor shown) =>
        shown.Host.Get<ExtensionComposition>().GetService<IBufferTagAggregatorFactoryService>().CreateTagAggregator<IClassificationTag>(shown.View.TextBuffer);

    private static List<string> WordsOf(ShownEditor shown)
    {
        var classifier = shown.Host.Get<ExtensionComposition>().GetService<IClassifierAggregatorService>().GetClassifier(shown.View.TextBuffer);
        var text = shown.View.TextSnapshot;

        return [.. classifier.GetClassificationSpans(new SnapshotSpan(text, 0, text.Length)).Select(word => $"{word.ClassificationType.Classification}: {word.Span.GetText()}")];
    }
}
