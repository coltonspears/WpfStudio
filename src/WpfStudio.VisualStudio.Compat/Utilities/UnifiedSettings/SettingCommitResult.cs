namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// What came of saving changes.
/// </summary>
/// <param name="Outcome">Whether they have been saved.</param>
/// <param name="Message">Why not.</param>
public record SettingCommitResult(SettingCommitOutcome Outcome, string Message);
