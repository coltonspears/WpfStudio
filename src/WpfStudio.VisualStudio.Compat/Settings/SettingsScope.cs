namespace Microsoft.VisualStudio.Settings;

/// <summary>
/// Who set a setting.
/// </summary>
[Flags]
public enum SettingsScope
{
    Configuration = 1,
    UserSettings = 2
}
