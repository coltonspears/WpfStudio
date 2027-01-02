namespace WpfStudio.Extensibility.Contributions.Settings;

/// <summary>
/// Settings under one heading.
/// </summary>
/// <param name="Title">The heading.</param>
/// <param name="Settings">The settings.</param>
public sealed record SettingsGroup(string Title, IReadOnlyList<Setting> Settings);
