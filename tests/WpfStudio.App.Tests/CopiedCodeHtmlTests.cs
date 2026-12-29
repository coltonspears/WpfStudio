using System.Windows;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

/// <summary>What copied code looks like in a mail or a document. The clipboard itself is left alone: only the data for it is made.</summary>
public sealed class CopiedCodeHtmlTests
{
    [Fact]
    public Task CodeIsCopiedInColoursForAWhitePage() => WpfTest.RunAsync(async () =>
    {
        const string code = "class A\r\n{\r\n    List<int> all = null; // a & b\r\n}\r\n";
        await EditorTest.InEditorAsync("Copied.cs", code, editor =>
        {
            editor.Select(0, code.IndexOf('}') + 1);
            var data = editor.TextArea.Selection.CreateDataObject(editor.TextArea);
            // The editor's own HTML is left out: it has the colours of the theme.
            Assert.False(data.GetDataPresent(DataFormats.Html));

            editor.TextArea.RaiseEvent(new DataObjectCopyingEventArgs(data, isDragDrop: true));
            var html = Assert.IsType<string>(data.GetData(DataFormats.Html));
            var keyword = Palette.Light.Colors["SyntaxKeyword"];
            Assert.Contains($"<span style=\"color:#{keyword.R:X2}{keyword.G:X2}{keyword.B:X2}\">class</span>", html, StringComparison.Ordinal);
            Assert.Contains("<br>&nbsp;&nbsp;&nbsp;&nbsp;", html, StringComparison.Ordinal);
            Assert.Contains("&lt;", html, StringComparison.Ordinal);
            Assert.Contains("a &amp; b", html, StringComparison.Ordinal);
            Assert.Equal(3, html.Split("<br>").Length - 1);
            Assert.Equal(code[..(code.IndexOf('}') + 1)], data.GetText());
            return Task.CompletedTask;
        });
    });
}
