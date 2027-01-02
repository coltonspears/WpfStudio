namespace WpfStudio.Extensions.Menus;

/// <summary>
/// A rule that shows a command while a condition holds, before its package is loaded.
/// </summary>
/// <param name="Key">The command.</param>
/// <param name="Context">The condition.</param>
public sealed record CommandVisibility(CommandKey Key, Guid Context);
