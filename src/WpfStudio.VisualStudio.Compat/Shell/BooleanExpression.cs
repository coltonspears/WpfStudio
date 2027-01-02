namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// An expression of names with <c>&amp;</c>, <c>|</c>, <c>!</c> and brackets, such as <c>(CSharp | VB) &amp; !Test</c>.
/// </summary>
internal sealed class BooleanExpression
{
    private const string Operators = "&|!()";

    private readonly string _text;
    private readonly Func<string, bool> _isTrue;
    private int _at;

    private BooleanExpression(string text, Func<string, bool> isTrue)
    {
        _text = text;
        _isTrue = isTrue;
    }

    private char Next
    {
        get
        {
            while (_at < _text.Length && char.IsWhiteSpace(_text[_at]))
            {
                _at++;
            }

            return _at < _text.Length ? _text[_at] : '\0';
        }
    }

    /// <summary>
    /// Whether an expression holds.
    /// </summary>
    /// <param name="text">The expression.</param>
    /// <param name="isTrue">Whether a name holds.</param>
    /// <returns>False for an expression that can't be read too.</returns>
    public static bool Holds(string text, Func<string, bool> isTrue)
    {
        var expression = new BooleanExpression(text, isTrue);

        return expression.ReadEither() && expression.Next == '\0';
    }

    private bool ReadEither()
    {
        var holds = ReadBoth();
        while (Skip('|'))
        {
            // Both sides are always read, or the rest of the text would be taken for part of the other operator.
            holds |= ReadBoth();
        }

        return holds;
    }

    private bool ReadBoth()
    {
        var holds = ReadOne();
        while (Skip('&'))
        {
            holds &= ReadOne();
        }

        return holds;
    }

    private bool ReadOne()
    {
        if (Skip('!'))
        {
            return !ReadOne();
        }

        if (Skip('('))
        {
            var holds = ReadEither();

            return Skip(')') && holds;
        }

        _ = Next;
        var start = _at;
        while (_at < _text.Length && !Operators.Contains(_text[_at], StringComparison.Ordinal))
        {
            _at++;
        }

        var name = _text[start.._at].Trim();

        return name.Length > 0 && _isTrue(name);
    }

    private bool Skip(char expected)
    {
        if (Next != expected)
        {
            return false;
        }

        // Some write && and ||.
        _at += _at + 1 < _text.Length && expected is '&' or '|' && _text[_at + 1] == expected ? 2 : 1;

        return true;
    }
}
