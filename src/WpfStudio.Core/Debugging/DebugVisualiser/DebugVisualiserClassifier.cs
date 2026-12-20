namespace WpfStudio.Core.Debugging.DebugVisualiser;

/// <summary>Which visualiser a value opens in; <see cref="None"/> when neither has anything to add to its line.</summary>
public enum DebugVisualiserKind { None, Text, Table }

/// <summary>Decides from what the debugger prints, without reading anything more, whether a value is worth a visualiser.</summary>
public static class DebugVisualiserClassifier
{
    // Generic collections by their name without namespace or type arguments. A type outside this list is offered the
    // table when its name says it is a list, set, map or array, as most collection types' names do.
    private static readonly HashSet<string> CollectionNames = new(StringComparer.Ordinal)
    {
        "List", "Dictionary", "HashSet", "SortedSet", "Queue", "Stack", "LinkedList", "SortedDictionary", "SortedList", "ObservableCollection",
        "Collection", "ReadOnlyCollection", "ReadOnlyObservableCollection", "ReadOnlyDictionary", "BindingList", "ImmutableArray", "ImmutableList",
        "ImmutableDictionary", "ImmutableHashSet", "ConcurrentDictionary", "ConcurrentQueue", "ConcurrentBag", "ConcurrentStack", "FrozenSet", "FrozenDictionary",
        "IEnumerable", "ICollection", "IList", "IDictionary", "IReadOnlyCollection", "IReadOnlyList", "IReadOnlyDictionary", "ISet", "IReadOnlySet",
        "ArrayList", "Hashtable", "BitArray"
    };

    private static readonly string[] CollectionSuffixes = ["Collection", "List", "Set", "Dictionary", "Array", "Queue", "Stack", "Map"];

    /// <summary>netcoredbg prints <c>string</c>; other debuggers print <c>System.String</c> or <c>string {System.String}</c>.</summary>
    public static bool IsStringType(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return false;
        var name = type.Trim();
        return name is "string" or "System.String" or "String" || name.StartsWith("string {", StringComparison.Ordinal);
    }

    /// <summary>
    /// A string opens as text, unless it is null or so short and single-line that its line already shows all of it.
    /// A value with members opens as a table when its type is an array or a collection. Rows with no type (a placeholder,
    /// an error) open in nothing.
    /// </summary>
    public static DebugVisualiserKind Classify(string? type, string value, bool hasChildren)
    {
        if (IsStringType(type))
            return DebugVisualiserLiteral.Parse(value) is { } text && (text.IsCut || text.Text.Length > 0) ? DebugVisualiserKind.Text : DebugVisualiserKind.None;
        if (hasChildren && IsCollectionType(type)) return DebugVisualiserKind.Table;
        return DebugVisualiserKind.None;
    }

    /// <summary>An array (<c>int[]</c>, <c>int[,]</c>) or a type whose name says it holds items.</summary>
    public static bool IsCollectionType(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return false;
        var name = type.Trim();
        // "Customer[] {Shop.Customer[]}" and similar: the first part is the declared type.
        var brace = name.IndexOf(" {", StringComparison.Ordinal);
        if (brace > 0) name = name[..brace];
        if (name.EndsWith(']')) return true;
        if (name.EndsWith('?')) return false;
        if (name.StartsWith("System.Data.", StringComparison.Ordinal)) return false; // A DataTable's rows cannot be listed without running its code.
        var generic = name.IndexOf('<', StringComparison.Ordinal);
        var plain = generic < 0 ? name : name[..generic];
        var dot = plain.LastIndexOf('.');
        if (dot >= 0) plain = plain[(dot + 1)..];
        // A nested type such as "Dictionary<K, V>.KeyCollection" names the collection last.
        var nested = name.LastIndexOf(">.", StringComparison.Ordinal);
        if (nested >= 0) plain = name[(nested + 2)..];
        var tick = plain.IndexOf('`', StringComparison.Ordinal);
        if (tick >= 0) plain = plain[..tick];
        return CollectionNames.Contains(plain) || CollectionSuffixes.Any(suffix => plain.Length > suffix.Length && plain.EndsWith(suffix, StringComparison.Ordinal));
    }
}
