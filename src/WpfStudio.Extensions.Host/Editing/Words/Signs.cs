namespace WpfStudio.Extensions.Host.Editing.Words;

/// <summary>
/// Tells operators from punctuation, which the editor draws alike.
/// </summary>
internal static class Signs
{
    private const string Punctuation = "()[]{};,:";

    /// <summary>
    /// Whether a sign works out something, rather than only holding the code together.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="index">Where the sign is.</param>
    public static bool IsOperator(string line, int index)
    {
        var sign = line[index];
        if (sign is not ('<' or '>'))
        {
            return !Punctuation.Contains(sign);
        }

        var before = index == 0 ? ' ' : line[index - 1];
        var after = index == line.Length - 1 ? ' ' : line[index + 1];

        // Around the types of a generic name there is no space by habit, while a comparison has one and an arrow another sign.
        return char.IsWhiteSpace(before)
            || before is '=' or '-'
            || after is '='
            || (before == sign && IsOperator(line, index - 1));
    }
}
