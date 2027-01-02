namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// A group of things that are known of the window.
/// </summary>
public readonly struct ClientContextCategory : IEquatable<ClientContextCategory>
{
    private readonly string _name;

    internal ClientContextCategory(string name)
    {
        _name = name;
    }

    /// <summary>
    /// One that isn't in the list.
    /// </summary>
    /// <param name="name">Its name.</param>
    public static ClientContextCategory Custom(string name) => new(name);

    public static implicit operator string(ClientContextCategory value) => value.ToString();

    public static implicit operator ClientContextCategory(string name) => new(name);

    public static bool operator ==(ClientContextCategory left, ClientContextCategory right) => left.Equals(right);

    public static bool operator !=(ClientContextCategory left, ClientContextCategory right) => !left.Equals(right);

    public bool Equals(ClientContextCategory other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is ClientContextCategory other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";
}
