namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// A kind of file.
/// </summary>
public readonly struct DocumentType : IEquatable<DocumentType>
{
    private readonly string _name;

    internal DocumentType(string name)
    {
        _name = name;
    }

    /// <summary>
    /// One that isn't in the list.
    /// </summary>
    /// <param name="name">Its name.</param>
    public static DocumentType Custom(string name) => new(name);

    public static implicit operator string(DocumentType value) => value.ToString();

    public static implicit operator DocumentType(string name) => new(name);

    public static bool operator ==(DocumentType left, DocumentType right) => left.Equals(right);

    public static bool operator !=(DocumentType left, DocumentType right) => !left.Equals(right);

    public bool Equals(DocumentType other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is DocumentType other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";

    /// <summary>
    /// Those that are always there.
    /// </summary>
    public static class KnownValues
    {
        public static DocumentType Code => new("code");

        public static DocumentType PlainText => new("plaintext");

        public static DocumentType Text => new("text");
    }
}
