using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Tells what the user typed from what an agent put around it. Agents store both as the user's message.
/// </summary>
internal static partial class PromptText
{
    private const int TitleLength = 90;
    private const string InstructionsHeading = "# AGENTS.md instructions";
    private const string RequestHeading = "## My request for Codex:";

    /// <summary>
    /// The part of a stored message the user typed; empty when the agent added all of it.
    /// </summary>
    public static string Typed(string message)
    {
        var typed = new StringBuilder();
        var rest = message;
        while (LeadingElement().Match(rest) is { Success: true } opening)
        {
            var name = opening.Groups["name"].Value;
            var closing = "</" + name + ">";
            var end = rest.IndexOf(closing, opening.Length, StringComparison.Ordinal);
            if (end < 0)
            {
                break;
            }

            // Cursor puts what was typed into the first of these, and Claude's app what was pasted into the second.
            if (name is "user_query" or "pasted_content")
            {
                typed.AppendLine(rest[opening.Length..end].Trim());
            }

            rest = rest[(end + closing.Length)..];
        }

        // Codex's app lists the open files first and then gives the request under this heading.
        var request = rest.IndexOf(RequestHeading, StringComparison.Ordinal);
        typed.Append(request < 0 ? rest : rest[(request + RequestHeading.Length)..]);
        var text = typed.ToString().Trim();

        return text.StartsWith(InstructionsHeading, StringComparison.Ordinal) ? "" : text;
    }

    /// <summary>
    /// A title of one line made from a name or a prompt; empty when there is nothing to make it from.
    /// </summary>
    public static string Title(string? text)
    {
        var line = Typed(text ?? "")
            .Split('\n')
            .Select(candidate => candidate.Trim().TrimStart('#', ' '))
            .FirstOrDefault(candidate => candidate.Length > 0) ?? "";

        return line.Length <= TitleLength ? line : line[..TitleLength].TrimEnd() + "…";
    }

    // Agents name what they add with a hyphen or an underscore, which a XAML or HTML element a user pastes hardly ever has.
    [GeneratedRegex(@"\A\s*<(?<name>timestamp|[a-z][a-z0-9]*(?:[-_][a-z0-9]+)+)(?:\s[^>]*)?>", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingElement();
}
