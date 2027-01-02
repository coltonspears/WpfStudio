namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// Whether a setting could be read, and if not, why.
/// </summary>
public enum SettingRetrievalOutcome
{
    Success = 0,
    FailedValidation = 1,
    NotRegistered = 2,
    NotPersisted = 3,
    InvalidType = 4,
    InternalError = 5,
    NoMigration = 6,
    MigrationFailed = 7,
    NotSupportedInClassicMode = 8,
}
