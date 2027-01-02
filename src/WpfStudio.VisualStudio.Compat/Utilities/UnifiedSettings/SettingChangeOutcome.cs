namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// Whether a change waits to be saved, and if not, why.
/// </summary>
public enum SettingChangeOutcome
{
    PendingCommit = 0,
    PendingCommitWithoutValidation = 1,
    Denied = 2,
    InvalidValue = 3,
    NoMigration = 4,
    MigrationFailed = 5,
    InternalError = 6,
    NotSupportedInClassicMode = 7,
}
