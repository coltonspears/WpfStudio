namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// A version of .NET that an extension runs on.
/// </summary>
public readonly struct DotnetTarget : IEquatable<DotnetTarget>
{
    private readonly string _name;

    internal DotnetTarget(string name)
    {
        _name = name;
    }

    /// <summary>
    /// One that isn't in the list.
    /// </summary>
    /// <param name="name">Its name.</param>
    public static DotnetTarget Custom(string name) => new(name);

    public static DotnetTarget Net8 => new("net8.0");

    public static implicit operator string(DotnetTarget value) => value.ToString();

    public static implicit operator DotnetTarget(string name) => new(name);

    public static bool operator ==(DotnetTarget left, DotnetTarget right) => left.Equals(right);

    public static bool operator !=(DotnetTarget left, DotnetTarget right) => !left.Equals(right);

    public bool Equals(DotnetTarget other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is DotnetTarget other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";
}
