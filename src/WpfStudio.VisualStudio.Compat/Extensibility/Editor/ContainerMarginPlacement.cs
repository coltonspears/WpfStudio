namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// An edge of the editor.
/// </summary>
public readonly struct ContainerMarginPlacement : IEquatable<ContainerMarginPlacement>
{
    private readonly string _name;

    internal ContainerMarginPlacement(string name)
    {
        _name = name;
    }

    /// <summary>
    /// One that isn't in the list.
    /// </summary>
    /// <param name="name">Its name.</param>
    public static ContainerMarginPlacement Custom(string name) => new(name);

    public static implicit operator string(ContainerMarginPlacement value) => value.ToString();

    public static implicit operator ContainerMarginPlacement(string name) => new(name);

    public static bool operator ==(ContainerMarginPlacement left, ContainerMarginPlacement right) => left.Equals(right);

    public static bool operator !=(ContainerMarginPlacement left, ContainerMarginPlacement right) => !left.Equals(right);

    public bool Equals(ContainerMarginPlacement other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is ContainerMarginPlacement other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";

    /// <summary>
    /// Those that are always there.
    /// </summary>
    public static class KnownValues
    {
        public static ContainerMarginPlacement Bottom => new("Bottom");

        public static ContainerMarginPlacement BottomControl => new("BottomControl");

        public static ContainerMarginPlacement BottomRightCorner => new("BottomRightCorner");

        public static ContainerMarginPlacement HorizontalScrollBarContainer => new("HorizontalScrollBarContainer");

        public static ContainerMarginPlacement Left => new("Left");

        public static ContainerMarginPlacement LeftSelection => new("LeftSelection");

        public static ContainerMarginPlacement Right => new("Right");

        public static ContainerMarginPlacement RightControl => new("RightControl");

        public static ContainerMarginPlacement Top => new("Top");

        public static ContainerMarginPlacement VerticalScrollBar => new("VerticalScrollBar");

        public static ContainerMarginPlacement VerticalScrollBarContainer => new("VerticalScrollBarContainer");
    }
}
