using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensibility;

/// <summary>
/// What a command is called and where it goes.
/// </summary>
/// <param name="Title">Its text.</param>
public sealed record CommandOptions(string Title)
{
    /// <summary>
    /// A longer explanation, shown as a tooltip.
    /// </summary>
    public string Detail { get; init; } = "";

    /// <summary>
    /// The name of one of WpfStudio's icons, or empty.
    /// </summary>
    public string Icon { get; init; } = "";

    /// <summary>
    /// The shortcut it starts out with, such as <c>Ctrl+Alt+T</c>, or empty. The user can change it.
    /// </summary>
    public string Shortcut { get; init; } = "";

    /// <summary>
    /// The menus it is in: some of <see cref="MenuPlaces"/>, or menus of its own. The command palette has it in any case.
    /// </summary>
    public IReadOnlyList<string> Places { get; init; } = [MenuPlaces.Extensions];

    /// <summary>
    /// Keeps commands together: a line separates those of different groups.
    /// </summary>
    public string Group { get; init; } = "";
}
