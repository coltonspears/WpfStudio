namespace Microsoft.VisualStudio.Extensibility.ToolWindows;

/// <summary>
/// Where a tool window opens first.
/// </summary>
public readonly struct ToolWindowPlacement : IEquatable<ToolWindowPlacement>
{
    private readonly string _name;

    internal ToolWindowPlacement(string name)
    {
        _name = name;
    }

    public static ToolWindowPlacement DocumentWell => new("DocumentWell");

    public static ToolWindowPlacement Floating => new("Floating");

    /// <summary>
    /// Beside another tool window.
    /// </summary>
    /// <param name="toolWindow">The other one's id.</param>
    public static ToolWindowPlacement DockedTo(Guid toolWindow) => new(toolWindow.ToString("D"));

    public static implicit operator ToolWindowPlacement(Guid toolWindow) => DockedTo(toolWindow);

    public static implicit operator string(ToolWindowPlacement value) => value.ToString();

    public static bool operator ==(ToolWindowPlacement left, ToolWindowPlacement right) => left.Equals(right);

    public static bool operator !=(ToolWindowPlacement left, ToolWindowPlacement right) => !left.Equals(right);

    public bool Equals(ToolWindowPlacement other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is ToolWindowPlacement other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";
}
