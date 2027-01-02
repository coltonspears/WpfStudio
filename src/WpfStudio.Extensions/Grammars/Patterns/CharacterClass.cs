using System.Text;

namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// What stands between brackets in a pattern. Grammars put brackets within brackets and use "&amp;&amp;", which .NET can't.
/// </summary>
internal sealed class CharacterClass
{
    private readonly StringBuilder _items = new();
    private readonly List<string> _others = [];

    /// <summary>
    /// Whether it stands for all other characters.
    /// </summary>
    public bool IsNegated { get; init; }

    /// <summary>
    /// What a character has to be as well. Null for nothing.
    /// </summary>
    public CharacterClass? Limit { get; set; }

    /// <summary>
    /// Adds characters, in .NET's words.
    /// </summary>
    /// <param name="items">The characters.</param>
    public void Add(string items) => _items.Append(items);

    /// <summary>
    /// Adds a pattern for one character, which .NET can't have within brackets.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    public void AddPattern(string pattern) => _others.Add(pattern);

    /// <summary>
    /// Adds what stands between brackets within these.
    /// </summary>
    /// <param name="inner">The inner brackets.</param>
    public void Add(CharacterClass inner)
    {
        if (inner.IsNegated || inner.Limit is not null)
        {
            _others.Add(inner.Write());

            return;
        }

        _items.Append(inner._items);
        _others.AddRange(inner._others);
    }

    /// <summary>
    /// Writes it as a pattern for .NET.
    /// </summary>
    public string Write()
    {
        if (_others.Count == 0 && Limit is null)
        {
            return _items.Length == 0 ? "(?!)" : $"[{(IsNegated ? "^" : "")}{_items}]";
        }

        IEnumerable<string> own = _items.Length == 0 ? [] : [$"[{_items}]"];
        var all = string.Join('|', own.Concat(_others));
        if (Limit is not null)
        {
            all = $"(?={Limit.Write()})(?:{all})";
        }

        return IsNegated ? $"(?:(?!{all})[\\s\\S])" : $"(?:{all})";
    }
}
