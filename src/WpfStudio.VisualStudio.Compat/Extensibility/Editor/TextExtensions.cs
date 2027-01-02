namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Reads parts of texts.
/// </summary>
public static class TextExtensions
{
    public static string CopyToString(this TextRange text) => text.ToString();

    public static bool StartsWith(this TextRange text, string value, bool ignoreCase = false) => text.ToString().StartsWith(value, ComparisonOf(ignoreCase));

    public static bool EndsWith(this TextRange text, string value, bool ignoreCase = false) => text.ToString().EndsWith(value, ComparisonOf(ignoreCase));

    public static int IndexOf(this TextRange text, string value, bool ignoreCase = false) => text.ToString().IndexOf(value, ComparisonOf(ignoreCase));

    public static int LastIndexOf(this TextRange text, string value, bool ignoreCase = false) => text.ToString().LastIndexOf(value, ComparisonOf(ignoreCase));

    private static StringComparison ComparisonOf(bool ignoreCase) => ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
