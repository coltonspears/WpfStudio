using ICSharpCode.AvalonEdit.Document;
using WpfStudio.Core.Text.MultiCaret;

namespace WpfStudio.App.Controls.Editor;

/// <summary>The editor's document as the caret logic reads it: characters and lines straight from AvalonEdit's trees, without copying the text.</summary>
internal sealed class MultiCaretDocumentText(TextDocument document) : IMultiCaretText
{
    public int Length => document.TextLength;
    public char this[int offset] => document.GetCharAt(offset);
    public string Substring(int offset, int length) => document.GetText(offset, length);
    public int IndexOf(string value, int start, int count) => document.IndexOf(value, start, count, StringComparison.Ordinal);
    public MultiCaretLine LineAt(int offset) => Line(document.GetLineByOffset(Math.Clamp(offset, 0, document.TextLength)));
    public MultiCaretLine? Line(int number) => number >= 1 && number <= document.LineCount ? Line(document.GetLineByNumber(number)) : null;
    private static MultiCaretLine Line(DocumentLine line) => new(line.LineNumber, line.Offset, line.EndOffset, line.DelimiterLength);
}
