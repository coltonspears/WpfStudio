#nullable enable
namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// What came of reading a setting.
/// </summary>
/// <typeparam name="T">The kind of value.</typeparam>
/// <param name="Outcome">Whether it could be read.</param>
/// <param name="Message">Why not.</param>
/// <param name="Value">The value.</param>
public record SettingRetrieval<T>(SettingRetrievalOutcome Outcome, string? Message, T? Value);
