namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// What came of asking for a change.
/// </summary>
/// <param name="Outcome">Whether the change waits to be saved.</param>
/// <param name="CommitWillChangeEffectiveValue">Whether saving it changes the value that is read.</param>
/// <param name="Message">Why it doesn't wait.</param>
public record SettingChangeResult(SettingChangeOutcome Outcome, bool CommitWillChangeEffectiveValue, string Message);
