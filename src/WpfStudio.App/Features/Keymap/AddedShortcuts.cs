using WpfStudio.Core.Keymap;

namespace WpfStudio.App.Features.Keymap;

/// <summary>
/// A command that was added at run time, with the shortcuts it starts out with.
/// </summary>
/// <param name="Id">The command's id in the keymap.</param>
/// <param name="Name">What the keyboard page calls it.</param>
/// <param name="Category">The heading it stands below.</param>
/// <param name="Shortcuts">Its shortcuts. One that WpfStudio itself uses is left out.</param>
public sealed record AddedShortcuts(string Id, string Name, string Category, IReadOnlyList<Shortcut> Shortcuts);
