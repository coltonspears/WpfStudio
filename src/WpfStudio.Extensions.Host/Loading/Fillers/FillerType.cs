namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// A type that an extension uses and WpfStudio doesn't have.
/// </summary>
/// <param name="space">Its namespace, empty for a nested type.</param>
/// <param name="name">Its name.</param>
/// <param name="outer">The type it is nested in.</param>
internal sealed class FillerType(string space, string name, FillerType? outer)
{
    /// <summary>
    /// The type's namespace.
    /// </summary>
    public string Namespace { get; } = space;

    /// <summary>
    /// The type's name as it is in metadata, such as <c>List`1</c>.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// The type's full name.
    /// </summary>
    public string FullName { get; } = outer is null ? $"{space}.{name}" : $"{outer.FullName}+{name}";

    /// <summary>
    /// How many type parameters it has, those of the type around it included.
    /// </summary>
    public int Arity { get; } = (outer?.Arity ?? 0) + OwnArity(name);

    /// <summary>
    /// What it is taken for. An interface's name starts with an I, and so far that is all there is to go by.
    /// </summary>
    public FillerKind Kind { get; set; } = name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? FillerKind.Interface : FillerKind.Class;

    /// <summary>
    /// The members that the extension uses.
    /// </summary>
    public HashSet<FillerMember> Members { get; } = [];

    /// <summary>
    /// The types nested in it.
    /// </summary>
    public Dictionary<string, FillerType> Nested { get; } = [];

    private static int OwnArity(string name) => int.TryParse(name.AsSpan(name.LastIndexOf('`') + 1), out var arity) && name.Contains('`') ? arity : 0;
}
