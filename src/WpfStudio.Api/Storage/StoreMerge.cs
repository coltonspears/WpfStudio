using WpfStudio.Api.Models;

namespace WpfStudio.Api.Storage;

/// <summary>
/// Puts values that sending changed (captured variables and OAuth tokens) into a copy of a collection or environment
/// that was loaded or edited before, without taking anything else from either side.
/// </summary>
public static class StoreMerge
{
    /// <summary>Sets each variable's value, or adds it; a variable that was secret stays secret. True when anything changed.</summary>
    public static bool SetVariables(List<KeyValue> target, IEnumerable<KeyValue> values)
    {
        var changed = false;
        foreach (var value in values)
        {
            var name = value.Key.Trim();
            var existing = target.FirstOrDefault(variable => variable.Key.Trim() == name);
            if (existing is null)
            {
                target.Add(ApiJson.Clone(value));
                changed = true;
            }
            else if (existing.Value != value.Value || !existing.Enabled || value.Secret && !existing.Secret)
            {
                existing.Value = value.Value;
                existing.Enabled = true;
                existing.Secret |= value.Secret;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Gives the saved request with this id its new OAuth token. True when the request has its own OAuth settings.</summary>
    public static bool SetRequestToken(ApiCollection collection, string requestId, OAuthToken token)
    {
        if (collection.AllRequests().FirstOrDefault(entry => entry.Request.Id == requestId).Request is not { Auth.OAuth: { } settings }) return false;
        settings.Token = ApiJson.Clone(token);
        return true;
    }

    /// <summary>Gives the collection's own OAuth sign-in its new token. True when it has OAuth settings.</summary>
    public static bool SetCollectionToken(ApiCollection collection, OAuthToken token)
    {
        if (collection.Auth.OAuth is not { } settings) return false;
        settings.Token = ApiJson.Clone(token);
        return true;
    }

    /// <summary>
    /// The variables an editor saves when values may have been captured while it was open: the editor's rows, except that a
    /// variable the editor left as it was when it opened takes the value it has now, and one added since is kept.
    /// </summary>
    /// <param name="opened">The variables as the editor loaded them.</param>
    /// <param name="current">The variables as they are now, after any sends.</param>
    /// <param name="edited">The editor's rows.</param>
    public static List<KeyValue> KeepNewerValues(IReadOnlyList<KeyValue> opened, IReadOnlyList<KeyValue> current, List<KeyValue> edited)
    {
        var result = edited.Select(ApiJson.Clone).ToList();
        foreach (var now in current)
        {
            var name = now.Key.Trim();
            var before = opened.FirstOrDefault(variable => variable.Key.Trim() == name);
            var mine = result.FirstOrDefault(variable => variable.Key.Trim() == name);
            if (before is null && mine is null) result.Add(ApiJson.Clone(now));
            else if (before is not null && mine is not null && now.Value != before.Value && mine.Value == before.Value)
            {
                mine.Value = now.Value;
                mine.Secret |= now.Secret;
            }
        }
        return result;
    }

    /// <summary>The token an editor saves: its own when the user got or cleared one in it, otherwise the one there is now.</summary>
    public static OAuthToken? KeepNewerToken(OAuthToken? opened, OAuthToken? current, OAuthToken? edited) =>
        SameToken(edited, opened) && !SameToken(current, opened) ? current : edited;

    // A renewal can return the access token it already had, with a new refresh token or a later expiry.
    private static bool SameToken(OAuthToken? one, OAuthToken? other) =>
        one is null || other is null ? one is null && other is null
        : one.AccessToken == other.AccessToken && one.RefreshToken == other.RefreshToken && one.TokenType == other.TokenType
            && one.Scope == other.Scope && one.ExpiresAt == other.ExpiresAt && one.ObtainedAt == other.ObtainedAt;
}
