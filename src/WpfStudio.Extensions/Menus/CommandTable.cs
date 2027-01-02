using System.Text.Json.Serialization;

namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The menus, commands and keys of one package, read from the table its build compiled.
/// </summary>
public sealed record CommandTable
{
    /// <summary>
    /// The menus, toolbars and context menus.
    /// </summary>
    public IReadOnlyList<CommandMenu> Menus { get; init; } = [];

    /// <summary>
    /// The groups.
    /// </summary>
    public IReadOnlyList<CommandGroup> Groups { get; init; } = [];

    /// <summary>
    /// The commands.
    /// </summary>
    public IReadOnlyList<CommandButton> Buttons { get; init; } = [];

    /// <summary>
    /// The dropdowns.
    /// </summary>
    public IReadOnlyList<CommandCombo> Combos { get; init; } = [];

    /// <summary>
    /// The further places.
    /// </summary>
    public IReadOnlyList<CommandPlacement> Placements { get; init; } = [];

    /// <summary>
    /// The rules that show commands.
    /// </summary>
    public IReadOnlyList<CommandVisibility> Visibilities { get; init; } = [];

    /// <summary>
    /// The keys.
    /// </summary>
    public IReadOnlyList<CommandKeyBinding> KeyBindings { get; init; } = [];

    /// <summary>
    /// The pictures with icons.
    /// </summary>
    public IReadOnlyList<CommandIconStrip> Icons { get; init; } = [];

    /// <summary>
    /// The commands of Visual Studio that the extension says it uses.
    /// </summary>
    public IReadOnlyList<CommandKey> UsedCommands { get; init; } = [];

    /// <summary>
    /// The names the extension's source gave to GUIDs.
    /// </summary>
    public IReadOnlyDictionary<Guid, string> SetNames { get; init; } = new Dictionary<Guid, string>();

    /// <summary>
    /// The names the extension's source gave to numbers. They help in tests and reports, and are left out when the table is saved.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<CommandKey, string> KeyNames { get; init; } = new Dictionary<CommandKey, string>();
}
