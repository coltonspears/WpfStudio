using WpfStudio.Extensions.Host.Editing.Buffers;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Changes made one after the other, turned into changes of the first text.
/// </summary>
public sealed class TextEditsTests
{
    [Fact]
    public void TypedWordIsOneChange()
    {
        var edits = new TextEdits();

        edits.Add(3, 0, "a");
        edits.Add(4, 0, "b");
        edits.Add(5, 0, "c");

        Assert.Equal([new TextEdit(3, 0, "abc")], edits.All);
    }

    [Fact]
    public void ChangesApartStayApart()
    {
        var edits = new TextEdits();

        edits.Add(0, 1, "long");
        edits.Add(20, 2, "");

        Assert.Equal([new TextEdit(0, 1, "long"), new TextEdit(17, 2, "")], edits.All);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RandomChangesGiveTheSameText(int seed)
    {
        var random = new Random(seed);
        for (var round = 0; round < 300; round++)
        {
            var first = RandomText.Of(random, 40);
            var text = first;
            var edits = new TextEdits();
            for (var step = 0; step < 12; step++)
            {
                var start = random.Next(text.Length + 1);
                var length = random.Next(Math.Min(6, text.Length - start + 1));
                var added = RandomText.Of(random, random.Next(5));
                edits.Add(start, length, added);
                text = text[..start] + added + text[(start + length)..];
            }

            var result = edits.All.Reverse().Aggregate(first, (current, edit) => current[..edit.Start] + edit.Text + current[(edit.Start + edit.Length)..]);

            Assert.Equal(text, result);
            Assert.All(edits.All.Zip(edits.All.Skip(1)), pair => Assert.True(pair.First.Start + pair.First.Length < pair.Second.Start + 1));
        }
    }
}
