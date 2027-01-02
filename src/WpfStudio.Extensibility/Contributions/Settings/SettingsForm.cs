namespace WpfStudio.Extensibility.Contributions.Settings;

/// <summary>
/// A settings page that is a list of values, which WpfStudio draws itself.
/// </summary>
/// <param name="Groups">The values by heading.</param>
public sealed record SettingsForm(IReadOnlyList<SettingsGroup> Groups);
