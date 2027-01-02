namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// What has to hold for a setting to be read.
/// </summary>
[Flags]
public enum SettingReadOptions
{
    NoRequirements = 0,
    RequireRegistration = 1,
    RequireValidation = 3,
    NoFallbackToDefault = 4,
    ApplyMigration = 9,
}
