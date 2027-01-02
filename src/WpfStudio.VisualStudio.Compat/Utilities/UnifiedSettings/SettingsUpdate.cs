namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// Settings have changed.
/// </summary>
/// <param name="EventSource">Who changed them.</param>
/// <param name="ChangedSettingMonikers">The names of the settings.</param>
public record SettingsUpdate(Guid EventSource, HashSet<string> ChangedSettingMonikers);
