namespace WpfStudio.Contracts.Debugging;

/// <summary>What a line typed in the Immediate window asks for.</summary>
public abstract record ImmediateCommand
{
    private ImmediateCommand() { }

    /// <summary>Nothing but white space, <c>?</c> or <c>;</c>.</summary>
    public sealed record Nothing : ImmediateCommand;
    /// <summary>An expression to evaluate and print.</summary>
    public sealed record Evaluate(string Expression) : ImmediateCommand;
    /// <summary>
    /// An assignment. A compound one such as <c>x += 2</c> arrives as the target <c>x</c> and the value <c>x + (2)</c>, but only
    /// when the target is a name or member chain; one with a call or an index arrives as an <see cref="Evaluate"/> of the line.
    /// </summary>
    public sealed record Assign(string Target, string Value) : ImmediateCommand;

    /// <summary>
    /// Reads one line. A leading <c>?</c> (print, as in Visual Studio) and a trailing <c>;</c> are dropped. An assignment is
    /// told from an expression by a single <c>=</c> outside brackets, strings and comparisons, because adapters evaluate
    /// expressions and assign through a request of their own.
    /// </summary>
    public static ImmediateCommand Parse(string? line)
    {
        var text = (line ?? "").Trim();
        if (text.StartsWith('?')) text = text[1..].TrimStart();
        while (text.EndsWith(';')) text = text[..^1].TrimEnd();
        if (text.Length == 0) return new Nothing();
        if (FindAssignment(text) is not { } at) return new Evaluate(text);
        var (start, end) = at;
        var target = text[..start].Trim();
        var value = text[end..].Trim();
        var compound = text[start..(end - 1)];
        if (target.Length == 0 || value.Length == 0) return new Evaluate(text);
        if (compound.Length == 0) return new Assign(target, value);
        // The rewrite reads the target in the value and assigns to it again, so a call or an index in it would run twice.
        // Such a line goes to the adapter as written, which says what it makes of it.
        return IsNameOrMemberChain(target) ? new Assign(target, $"{target} {compound} ({value})") : new Evaluate(text);
    }

    /// <summary>A name, or names joined by dots, such as <c>order.Customer.Name</c>: no call, index or operator.</summary>
    private static bool IsNameOrMemberChain(string text) =>
        text.Split('.').All(part => part.Trim() is { Length: > 0 } name && (name[0] == '@' ? name[1..] : name) is { Length: > 0 } bare
            && (char.IsLetter(bare[0]) || bare[0] == '_') && bare.All(c => char.IsLetterOrDigit(c) || c == '_'));

    /// <summary>True when evaluating the line can change the program's state, so shown values should be read again: an assignment, a call, an increment or a decrement.</summary>
    public static bool MayChangeState(string? line) => Parse(line) switch
    {
        Assign => true,
        Evaluate evaluate => FindAssignment(evaluate.Expression) is not null || evaluate.Expression.Contains('(') || evaluate.Expression.Contains("++", StringComparison.Ordinal) || evaluate.Expression.Contains("--", StringComparison.Ordinal),
        _ => false
    };

    /// <summary>The span of the assignment operator, compound part included: for <c>x += 1</c> it covers <c>+=</c>.</summary>
    private static (int Start, int End)? FindAssignment(string text)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '"' or '\'')
            {
                i = SkipLiteral(text, i);
                continue;
            }
            if (c is '(' or '[' or '{')
            {
                depth++;
                continue;
            }
            if (c is ')' or ']' or '}')
            {
                depth--;
                continue;
            }
            if (c != '=' || depth != 0) continue;
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            var previous = i > 0 ? text[i - 1] : '\0';
            if (next is '=' or '>')
            {
                i++;
                continue;
            } // == and =>
            if (previous is '!' or '=') continue; // != and the second half of ==
            if (previous is '<' or '>')
            {
                // <= and >= compare; <<= and >>= assign.
                if (i >= 2 && text[i - 2] == previous) return (i - 2, i + 1);
                continue;
            }
            if (previous == '?') return null; // ??= has no plain rewrite; the adapter says what it makes of it.
            return previous is '+' or '-' or '*' or '/' or '%' or '&' or '|' or '^' ? (i - 1, i + 1) : (i, i + 1);
        }
        return null;
    }

    private static int SkipLiteral(string text, int start)
    {
        var quote = text[start];
        // A verbatim string ends at a quote that is not doubled; any other literal at a quote that is not escaped.
        var verbatim = quote == '"' && start > 0 && (text[start - 1] == '@' || start > 1 && text[start - 1] == '$' && text[start - 2] == '@');
        for (var i = start + 1; i < text.Length; i++)
        {
            if (verbatim && text[i] == '"' && i + 1 < text.Length && text[i + 1] == '"')
            {
                i++;
                continue;
            }
            if (!verbatim && text[i] == '\\')
            {
                i++;
                continue;
            }
            if (text[i] == quote) return i;
        }
        return text.Length;
    }
}

/// <summary>
/// The lines entered in the Immediate window, newest last, as Up and Down walk them. Stepping back from a half-typed
/// line keeps it, and stepping forward past the newest entry brings it back.
/// </summary>
public sealed class ImmediateHistory(int capacity = 200)
{
    private readonly List<string> entries = [];
    private int position;
    private string draft = "";

    public IReadOnlyList<string> Entries => entries;

    /// <summary>Records an entered line and returns to the end. Blank lines and a repeat of the newest entry are not recorded twice.</summary>
    public void Add(string? line)
    {
        var text = (line ?? "").Trim();
        if (text.Length > 0 && (entries.Count == 0 || entries[^1] != text))
        {
            entries.Add(text);
            if (entries.Count > Math.Max(1, capacity)) entries.RemoveAt(0);
        }
        position = entries.Count;
        draft = "";
    }

    /// <summary>The entry before the one shown, or null at the oldest. <paramref name="current"/> is what the input holds now, kept when leaving the end.</summary>
    public string? Previous(string? current)
    {
        if (position > entries.Count) position = entries.Count;
        if (position == 0) return null;
        if (position == entries.Count) draft = current ?? "";
        return entries[--position];
    }

    /// <summary>The entry after the one shown; past the newest, the line that was being typed. Null when already there.</summary>
    public string? Next()
    {
        if (position >= entries.Count) return null;
        return ++position == entries.Count ? draft : entries[position];
    }

    public void Clear()
    {
        entries.Clear();
        position = 0;
        draft = "";
    }
}
