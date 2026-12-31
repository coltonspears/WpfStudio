using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

public sealed class EditorLigatureTests
{
    private const string Code = "class A { bool B => 1 >= 0; }\r\n";

    [Fact]
    public Task ArrowOfAMemberIsDrawnInOnePiece() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Arrow.cs", Code, editor =>
    {
        Assert.Contains(Pieces(editor), piece => piece.Contains("=>", StringComparison.Ordinal));

        return Task.CompletedTask;
    }));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TextIsDrawnWithLigaturesAsTheSettingSays(bool isWanted) => WpfTest.RunAsync(() =>
    {
        var preferences = new EditorPreferences(new FontCatalog())
        {
            ShouldDrawLigatures = isWanted,
        };

        return EditorTest.InEditorAsync("Ligatures.cs", Code, editor =>
        {
            Assert.Equal(isWanted, editor.HasLigatures);
            Assert.All(Elements(editor), element => Assert.Equal(isWanted, element.TextRunProperties.TypographyProperties?.ContextualAlternates ?? true));

            return Task.CompletedTask;
        }, preferences);
    });

    private static IEnumerable<string> Pieces(EditorSurface editor) =>
        Elements(editor).Select(element => editor.Document.GetText(element.RelativeTextOffset, element.DocumentLength));

    private static IReadOnlyList<VisualLineElement> Elements(EditorSurface editor) =>
        editor.TextArea.TextView.GetOrConstructVisualLine(editor.Document.GetLineByNumber(1)).Elements;
}
