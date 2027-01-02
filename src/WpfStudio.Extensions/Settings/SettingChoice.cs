namespace WpfStudio.Extensions.Settings;

/// <summary>
/// One of the values that a setting can have.
/// </summary>
/// <param name="Value">The value as JSON.</param>
/// <param name="Title">What the user reads.</param>
public sealed record SettingChoice(string Value, string Title);
