namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// The names of some text, from the grammar's own name to the closest one.
/// </summary>
public sealed class ScopePath : IEquatable<ScopePath>
{
    private readonly int _hash;

    private ScopePath(ScopePath? outer, string name)
    {
        Outer = outer;
        Name = name;
        _hash = HashCode.Combine(outer?._hash ?? 0, name);
    }

    /// <summary>
    /// The names around this one. Null for the outermost.
    /// </summary>
    public ScopePath? Outer { get; }

    /// <summary>
    /// The closest name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Adds names.
    /// </summary>
    /// <param name="outer">The names so far.</param>
    /// <param name="names">One or more names with spaces between them. Null for none.</param>
    public static ScopePath? Add(ScopePath? outer, string? names)
    {
        if (names is null)
        {
            return outer;
        }

        // Nearly always it is a single one.
        if (!names.Contains(' ', StringComparison.Ordinal))
        {
            return names.Length == 0 ? outer : new ScopePath(outer, names);
        }

        return names
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Aggregate(outer, (all, name) => new ScopePath(all, name));
    }

    /// <inheritdoc/>
    public bool Equals(ScopePath? other)
    {
        var (one, two) = (this, other);
        while (!ReferenceEquals(one, two))
        {
            if (one is null || two is null || one._hash != two._hash || one.Name != two.Name)
            {
                return false;
            }

            (one, two) = (one.Outer, two.Outer);
        }

        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as ScopePath);

    /// <inheritdoc/>
    public override int GetHashCode() => _hash;

    /// <inheritdoc/>
    public override string ToString() => Outer is null ? Name : $"{Outer} {Name}";
}
