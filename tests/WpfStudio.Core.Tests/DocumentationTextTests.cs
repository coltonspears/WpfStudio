using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class DocumentationTextTests
{
    [Fact]
    public void ReadSummaryAndParametersComeWithoutTags()
    {
        const string comment = """
            /// <summary>
            /// Adds <paramref name="amount"/> to the
            /// <see cref="Account.Balance"/>.
            /// </summary>
            /// <param name="amount">What to add.</param>
            /// <returns>The new balance, or <see langword="null"/>.</returns>
            /// <exception cref="T:System.ArgumentException">It is negative.</exception>
            """;

        Assert.Equal(
            [
                new DocumentationPart("", "Adds amount to the Balance."),
                new DocumentationPart("amount", "What to add."),
                new DocumentationPart("Returns", "The new balance, or null."),
                new DocumentationPart("Throws ArgumentException", "It is negative."),
            ],
            DocumentationText.Read(comment));
    }

    [Theory]
    [InlineData("/// Just words.", "Just words.")]
    [InlineData("/// <summary>One.<para>Two.</para></summary>", "One.\nTwo.")]
    [InlineData("/// <summary>A <see cref=\"M:A.B.Of(System.Int32)\"/> call.</summary>", "A Of call.")]
    [InlineData("/// <summary>A <see cref=\"List{T}\"/>.</summary>", "A List<T>.")]
    [InlineData("/// <inheritdoc/>", "Has the documentation of what it overrides or implements.")]
    [InlineData("/// <summary>Not closed yet", "<summary>Not closed yet")]
    public void ReadOnePartGivesItsWords(string comment, string expected) =>
        Assert.Equal(expected, Assert.Single(DocumentationText.Read(comment)).Text);

    [Theory]
    [InlineData("/// <seealso cref=\"T:OtherType\"/>", "See also", "OtherType")]
    [InlineData("/// <seealso cref=\"T:OtherType\"></seealso>", "See also", "OtherType")]
    [InlineData("/// <seealso cref=\"T:OtherType\">Its partner.</seealso>", "See also", "Its partner.")]
    [InlineData("/// <seealso href=\"https://example.com/a\"/>", "See also", "https://example.com/a")]
    [InlineData("/// <exception cref=\"T:System.ArgumentException\"/>", "Throws", "ArgumentException")]
    [InlineData("/// <inheritdoc cref=\"M:A.Base.Run(System.Int32)\"/>", "", "Has the documentation of Run.")]
    public void ReadTagThatOnlyNamesSomethingKeepsTheName(string comment, string label, string text) =>
        Assert.Equal(new DocumentationPart(label, text), Assert.Single(DocumentationText.Read(comment)));
}
