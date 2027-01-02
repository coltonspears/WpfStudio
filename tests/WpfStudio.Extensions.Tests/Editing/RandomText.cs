namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Text that nobody chose.
/// </summary>
internal static class RandomText
{
    public static string Of(Random random, int length) => string.Concat(Enumerable.Range(0, length).Select(_ => random.Next(12) == 0 ? "\n" : ((char)('a' + random.Next(26))).ToString()));
}
