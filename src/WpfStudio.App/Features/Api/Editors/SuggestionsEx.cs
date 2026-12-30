using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Helpers for the suggestions of an editable dropdown.
/// </summary>
internal static class SuggestionsEx
{
    /// <summary>
    /// The suggestions with <paramref name="current"/> first when it is not among them. An editable dropdown whose chosen
    /// item leaves its list clears its text, and with it the test. A new response must not do that, and neither must one
    /// with nothing to suggest (a body that is not JSON), so the current value stays even in an otherwise empty list.
    /// </summary>
    public static IReadOnlyList<string> KeepCurrent(this IReadOnlyList<string> suggestions, string current) =>
        current.Length == 0 || suggestions.Contains(current, StringComparer.Ordinal) ? suggestions : [current, .. suggestions];

    /// <summary>
    /// The headers of the last response, or the ones worth testing while there has been none.
    /// </summary>
    public static IReadOnlyList<string> HeaderNamesOrCommon(this ResponseTargets targets) =>
        targets.HeaderNames.Count > 0 ? targets.HeaderNames : ResponseTargets.CommonHeaders;
}
