namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// How a change is kept.
/// </summary>
[Flags]
public enum SettingWriteOptions
{
    None = 0,
    ApplyMigration = 1,
}
