namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Something that is known of the window.
/// </summary>
public readonly struct ClientContextKey : IEquatable<ClientContextKey>
{
    private readonly string _name;

    internal ClientContextKey(string name)
    {
        _name = name;
    }

    /// <summary>
    /// One that isn't in the list.
    /// </summary>
    /// <param name="name">Its name.</param>
    public static ClientContextKey Custom(string name) => new(name);

    public static implicit operator string(ClientContextKey value) => value.ToString();

    public static implicit operator ClientContextKey(string name) => new(name);

    public static bool operator ==(ClientContextKey left, ClientContextKey right) => left.Equals(right);

    public static bool operator !=(ClientContextKey left, ClientContextKey right) => !left.Equals(right);

    public bool Equals(ClientContextKey other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is ClientContextKey other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";

    /// <summary>
    /// Those that are always there.
    /// </summary>
    public static class Shell
    {
        public static ClientContextKey ActiveEditorContentType => new("ActiveEditorContentType");

        public static ClientContextKey ActiveEditorFileName => new("ActiveEditorFileName");

        public static ClientContextKey ActiveSelectionFileName => new("ActiveSelectionFileName");

        public static ClientContextKey ActiveSelectionPath => new("ActiveSelectionPath");

        public static ClientContextKey ActiveSelectionUri => new("ActiveSelectionUri");
    }
}
