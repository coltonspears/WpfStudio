using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Operations;
using WpfStudio.Extensions.Host.Editing.Buffers;
using WpfStudio.Extensions.Host.Editing.Undo;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// WpfStudio's text and that of extensions, kept the same.
/// </summary>
public sealed class BufferLinkTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void RandomEditsFromBothSides(int seed)
    {
        using var parts = new EditorComposition();
        var random = new Random(seed);
        var (document, buffer) = Link(parts, RandomText.Of(random, 200));

        for (var step = 0; step < 1500; step++)
        {
            switch (random.Next(6))
            {
                case 0:
                    document.UndoStack.Undo();
                    break;
                case 1:
                    document.UndoStack.Redo();
                    break;
                case 2:
                    using (document.RunUpdate())
                    {
                        for (var part = 0; part < 4; part++)
                        {
                            Change(random, document.TextLength, document.Replace);
                        }
                    }

                    break;
                case 3:
                    Change(random, document.TextLength, document.Replace);
                    break;
                default:
                    Change(random, buffer.CurrentSnapshot.Length, (start, length, text) => buffer.Replace(new Span(start, length), text));
                    break;
            }

            Assert.Equal(document.Text, buffer.CurrentSnapshot.GetText());
        }
    }

    [Fact]
    public void AnswerToTypingReachesTheDocument()
    {
        using var parts = new EditorComposition();
        var (document, buffer) = Link(parts, "ab");
        var seen = new List<string>();
        buffer.Changed += (_, change) =>
        {
            seen.Add(document.Text);
            if (change.Changes[0].NewText == "(")
            {
                buffer.Insert(change.Changes[0].NewEnd, ")");
            }
        };

        document.Insert(1, "(");

        Assert.Equal("a()b", document.Text);
        Assert.Equal(document.Text, buffer.CurrentSnapshot.GetText());
        Assert.Equal(["a(b", "a()b"], seen);
    }

    [Fact]
    public void GroupOfChangesIsOneVersion()
    {
        using var parts = new EditorComposition();
        var (document, buffer) = Link(parts, "one two three");
        var version = buffer.CurrentSnapshot.Version.VersionNumber;

        using (document.RunUpdate())
        {
            document.Replace(0, 3, "1");
            document.Replace(2, 3, "2");
        }

        Assert.Equal("1 2 three", buffer.CurrentSnapshot.GetText());
        Assert.Equal(version + 1, buffer.CurrentSnapshot.Version.VersionNumber);
    }

    [Fact]
    public void RefusedChangeIsTakenBack()
    {
        using var parts = new EditorComposition();
        var (document, buffer) = Link(parts, "fixed text");
        using (var regions = buffer.CreateReadOnlyRegionEdit())
        {
            regions.CreateReadOnlyRegion(new Span(0, 5));
            regions.Apply();
        }

        document.Replace(1, 2, "");

        Assert.Equal("fixed text", document.Text);
        Assert.Equal("fixed text", buffer.CurrentSnapshot.GetText());
    }

    [Fact]
    public void TransactionIsUndoneAtOnce()
    {
        using var parts = new EditorComposition();
        var (document, buffer) = Link(parts, "text");
        var history = parts.Get<ITextUndoHistoryRegistry>().GetHistory(buffer);

        using (var transaction = history.CreateTransaction("Two changes"))
        {
            buffer.Insert(0, "a ");
            buffer.Insert(buffer.CurrentSnapshot.Length, " b");
            transaction.Complete();
        }

        Assert.Equal("a text b", document.Text);
        document.UndoStack.Undo();

        Assert.Equal("text", buffer.CurrentSnapshot.GetText());
        Assert.False(document.UndoStack.CanUndo);
    }

    [Fact]
    public void AbandonedTransactionLeavesNothing()
    {
        using var parts = new EditorComposition();
        var (document, buffer) = Link(parts, "text");
        var history = parts.Get<ITextBufferUndoManagerProvider>().GetTextBufferUndoManager(buffer).TextBufferUndoHistory;

        using (history.CreateTransaction("Never completed"))
        {
            buffer.Insert(0, "a ");
        }

        Assert.Equal("text", document.Text);
        Assert.Equal("text", buffer.CurrentSnapshot.GetText());
        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
    }

    private static LinkedText Link(EditorComposition parts, string text)
    {
        var document = new TextDocument(text);
        var buffer = parts.Get<ITextBufferFactoryService>().CreateTextBuffer(text, parts.Get<ITextBufferFactoryService>().PlaintextContentType);
        buffer.Properties.AddProperty(typeof(DocumentUndoHistory), new DocumentUndoHistory(document));
        _ = new BufferLink(document, buffer);

        return new LinkedText(document, buffer);
    }

    private static void Change(Random random, int length, Action<int, int, string> replace)
    {
        var start = random.Next(length + 1);
        replace(start, random.Next(Math.Min(8, length - start + 1)), RandomText.Of(random, random.Next(6)));
    }

    private sealed record LinkedText(TextDocument Document, ITextBuffer Buffer);
}
