using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// The groups of a pattern whose text is kept, found before the pattern is read, because it may refer to groups that come later.
/// </summary>
internal sealed partial class PatternGroups
{
    private readonly List<PatternGroup> _groups = [];

    /// <summary>
    /// Finds the groups.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    public PatternGroups(string pattern)
    {
        var cursor = new PatternCursor(pattern);
        var open = new Stack<OpenGroup>();
        var hasRemarks = false;
        var count = 0;
        while (!cursor.IsAtEnd)
        {
            switch (cursor.Take())
            {
                case '\\' when !cursor.IsAtEnd:
                    cursor.At++;
                    break;
                case '[':
                    _ = new CharacterClassReader(cursor).Read();
                    break;
                case '#' when hasRemarks:
                    SkipRemark(cursor);
                    break;
                case '(':
                    var name = ReadName(cursor);
                    var isKept = name is not null || cursor.Current != '?';
                    var options = isKept ? null : Options().Match(pattern, cursor.At);
                    var around = hasRemarks;
                    if (options is { Success: true })
                    {
                        hasRemarks = options.Groups[1].Value.Contains('x', StringComparison.Ordinal) || (hasRemarks && !options.Groups[2].Value.Contains('x', StringComparison.Ordinal));
                        cursor.At += options.Length;
                        if (options.Value.EndsWith(')'))
                        {
                            break;
                        }
                    }

                    open.Push(new OpenGroup(isKept ? new PatternGroup(++count, name, cursor.At, "") : null, around));
                    break;
                case ')' when open.TryPop(out var ended):
                    hasRemarks = ended.HasRemarks;
                    if (ended.Group is { } group)
                    {
                        _groups.Add(group with { Text = pattern[group.Start..(cursor.At - 1)] });
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Whether any of them has a name. .NET numbers those after all others.
    /// </summary>
    public bool HasNames => _groups.Any(group => group.Name is not null);

    /// <summary>
    /// Finds a group by what a reference calls it.
    /// </summary>
    /// <param name="reference">Its name or number.</param>
    public PatternGroup? Find(string reference) =>
        _groups.Find(group => group.Name == reference || group.Number.ToString(CultureInfo.InvariantCulture) == reference);

    /// <summary>
    /// Steps over the start of a group with a name.
    /// </summary>
    /// <param name="cursor">The place after the opening parenthesis.</param>
    /// <returns>The name, or null when the group has none.</returns>
    public static string? ReadName(PatternCursor cursor)
    {
        var back = cursor.At;
        if ((cursor.TryTake("?<") || cursor.TryTake("?P<")) && cursor.Current is not ('=' or '!'))
        {
            return cursor.TakeUntil('>');
        }

        if (cursor.TryTake("?'"))
        {
            return cursor.TakeUntil('\'');
        }

        cursor.At = back;

        return null;
    }

    private static void SkipRemark(PatternCursor cursor)
    {
        var end = cursor.Text.IndexOf('\n', cursor.At);
        cursor.At = end < 0 ? cursor.Text.Length : end;
    }

    // The options that are on, and after a hyphen those that are off.
    [GeneratedRegex(@"\G\?([a-z]*)(?:-([a-z]*))?[:)]")]
    private static partial Regex Options();

    private sealed record OpenGroup(PatternGroup? Group, bool HasRemarks);
}
