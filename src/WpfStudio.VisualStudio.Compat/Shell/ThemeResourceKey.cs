namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The key under which a colour of the theme is found.
/// </summary>
public sealed class ThemeResourceKey
{
    public ThemeResourceKey(Guid category, string name, ThemeResourceKeyType keyType)
    {
        Category = category;
        Name = name;
        KeyType = keyType;
    }

    public Guid Category { get; }

    public string Name { get; }

    public ThemeResourceKeyType KeyType { get; }

    public override bool Equals(object obj)
    {
        return obj is ThemeResourceKey other && other.Category == Category && other.Name == Name && other.KeyType == KeyType;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Category, Name, KeyType);
    }

    public override string ToString()
    {
        return $"{Name} {KeyType}";
    }
}
