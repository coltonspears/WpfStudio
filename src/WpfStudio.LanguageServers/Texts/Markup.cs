using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Languages;
using WpfStudio.LanguageServers.Connection;

namespace WpfStudio.LanguageServers.Texts;

/// <summary>
/// Reads the texts of servers, for which the protocol has several forms.
/// </summary>
internal static class Markup
{
    /// <summary>
    /// Reads all texts of an answer.
    /// </summary>
    /// <param name="value">The answer.</param>
    /// <returns>Texts and <see cref="MarkdownText"/>.</returns>
    public static IReadOnlyList<object> ReadAll(JToken? value)
    {
        if (value is JArray list)
        {
            return [.. list.Select(Read).OfType<object>()];
        }

        return Read(value) is { } text ? [text] : [];
    }

    /// <summary>
    /// Reads one text.
    /// </summary>
    /// <param name="value">The text in one of its forms.</param>
    /// <returns>A text or a <see cref="MarkdownText"/>. Null when there is none.</returns>
    public static object? Read(JToken? value)
    {
        if (Json.IsNothing(value))
        {
            return null;
        }

        if (value.Type == JTokenType.String)
        {
            return MarkdownOf(value.Value<string>());
        }

        var text = value.Part("value")?.Value<string>();
        if (value.Part("language")?.Value<string>() is { } language)
        {
            return MarkdownOf($"```{language}\n{text}\n```");
        }

        return value.Part("kind")?.Value<string>() == "markdown" ? MarkdownOf(text) : NullWhenEmpty(text);
    }

    /// <summary>
    /// Reads one text for a place that shows no markup.
    /// </summary>
    /// <param name="value">The text in one of its forms.</param>
    public static string? ReadPlain(JToken? value) => NullWhenEmpty(value?.Type == JTokenType.String ? value.Value<string>() : value.Part("value")?.Value<string>());

    private static MarkdownText? MarkdownOf(string? text) => NullWhenEmpty(text) is { } source ? new MarkdownText(source) : null;

    private static string? NullWhenEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
