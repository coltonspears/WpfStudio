namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// The kinds of entries in the protocol.
/// </summary>
internal static class EntryKinds
{
    /// <summary>
    /// The name that WpfStudio has for a kind.
    /// </summary>
    /// <param name="kind">The protocol's number.</param>
    /// <returns>The name. Null when WpfStudio has no picture for the kind.</returns>
    public static string? NameOf(int kind) => kind switch
    {
        2 or 3 or 4 => "method",
        5           => "field",
        6           => "local",
        7           => "class",
        8           => "interface",
        9           => "namespace",
        10          => "property",
        13          => "enum",
        14          => "keyword",
        15          => "snippet",
        20          => "enum member",
        12 or 21    => "constant",
        22          => "struct",
        23          => "event",
        24          => "operator",
        25          => "type parameter",
        _           => null
    };
}
