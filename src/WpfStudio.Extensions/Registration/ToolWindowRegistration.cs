namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A tool window of a package.
/// </summary>
/// <param name="Id">The window's GUID.</param>
/// <param name="Package">The package that creates it.</param>
/// <param name="ClassName">The full name of its class.</param>
/// <param name="Style">How it first appears: <c>Tabbed</c>, <c>Float</c>, <c>MDI</c> and so on.</param>
/// <param name="NextTo">The window it first appears beside.</param>
/// <param name="Orientation">The side of that window it first appears on.</param>
/// <param name="HasManyInstances">Whether more than one may be open.</param>
/// <param name="ShownIn">The conditions that show it by themselves.</param>
public sealed record ToolWindowRegistration(
    Guid Id,
    Guid Package,
    string ClassName,
    string Style,
    Guid? NextTo,
    string Orientation,
    bool HasManyInstances,
    IReadOnlyList<Guid> ShownIn);
