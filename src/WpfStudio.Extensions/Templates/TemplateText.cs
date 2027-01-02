using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Templates;

/// <summary>
/// Fills in the text of templates.
/// </summary>
public static partial class TemplateText
{
    /// <summary>
    /// Replaces the parameters of a text and keeps only those of its <c>$if$</c> parts that apply.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="values">What stands for each parameter, by names such as <c>$year$</c>.</param>
    /// <returns>The text to write. Names that nobody knows stay as they are.</returns>
    public static string Fill(string text, IReadOnlyDictionary<string, string> values)
    {
        var result = new StringBuilder(text.Length);
        var choices = new Stack<Choice>();
        var at = 0;
        foreach (Match mark in Mark().Matches(text))
        {
            if (IsShown(choices))
            {
                result.Append(text, at, mark.Index - at);
            }

            at = mark.Index + mark.Length;
            if (!Choose(choices, mark, values) && IsShown(choices))
            {
                result.Append(values.GetValueOrDefault(mark.Value, mark.Value));
            }
        }

        if (IsShown(choices))
        {
            result.Append(text, at, text.Length - at);
        }

        return result.ToString();
    }

    // Whether the mark was one of those that choose, and not a parameter.
    private static bool Choose(Stack<Choice> choices, Match mark, IReadOnlyDictionary<string, string> values)
    {
        switch (mark.Groups["word"].Value)
        {
            case "if" when mark.Groups["condition"].Success:
                choices.Push(new Choice(TemplateCondition.Holds(mark.Groups["condition"].Value, values)));

                return true;
            case "elseif" when mark.Groups["condition"].Success && choices.TryPop(out var choice):
                choices.Push(choice.Next(TemplateCondition.Holds(mark.Groups["condition"].Value, values)));

                return true;
            case "else" when choices.TryPop(out var choice):
                choices.Push(choice.Next(true));

                return true;
            case "endif" when choices.Count > 0:
                choices.Pop();

                return true;
            default:
                return false;
        }
    }

    private static bool IsShown(Stack<Choice> choices) => choices.All(choice => choice.IsActive);

    [GeneratedRegex(@"\$(?<word>if|elseif)\$\s*\((?<condition>[^()]*)\)|\$(?<word>\w+)\$")]
    private static partial Regex Mark();

    private sealed record Choice(bool IsActive)
    {
        private bool IsDecided { get; init; } = IsActive;

        public Choice Next(bool holds) => new(holds && !IsDecided) { IsDecided = IsDecided || holds };
    }
}
