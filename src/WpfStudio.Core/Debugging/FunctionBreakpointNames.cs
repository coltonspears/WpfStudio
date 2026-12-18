using WpfStudio.Contracts;

namespace WpfStudio.Core.Debugging;

/// <summary>Turns a symbol search into the names the debugger's "Break at function" box suggests.</summary>
public static class FunctionBreakpointNames
{
    /// <summary>The most names suggested at once.</summary>
    public const int MaxSuggestions = 20;

    /// <summary>
    /// Each method found, as <c>Type.Method</c> (the form the box's tooltip shows and the debugger takes), once, in the
    /// order the search ranked them. Constructors, properties and types are not functions a breakpoint names this way.
    /// </summary>
    public static IReadOnlyList<string> From(IEnumerable<SymbolSearchResult> symbols)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var symbol in symbols)
        {
            if (symbol.Kind != "Method" || symbol.Name.Length == 0) continue;
            var type = symbol.Container is { Length: > 0 } container ? container[(container.LastIndexOf('.') + 1)..] : "";
            // A generic type displays as Repository<T>; the debugger names it without the parameters.
            if (type.IndexOf('<', StringComparison.Ordinal) is var generic and >= 0) type = type[..generic];
            var name = type.Length == 0 ? symbol.Name : type + "." + symbol.Name;
            if (seen.Add(name)) names.Add(name);
            if (names.Count == MaxSuggestions) break;
        }
        return names;
    }
}
