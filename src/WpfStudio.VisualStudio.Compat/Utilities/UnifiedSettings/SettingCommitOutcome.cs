namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// Whether changes have been saved.
/// </summary>
public enum SettingCommitOutcome
{
    NoChangesQueued = 0,
    Success = 1,
    PendingApproval = 2,
    InternalError = 3,
}
