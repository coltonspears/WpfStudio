using System.Text;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Testing;

namespace WpfStudio.Api.Requests;

/// <summary>
/// Takes every credential of one send out of what a coding agent is given. A send can make new secrets: a renewed OAuth token, a
/// response value captured into a secret variable, a cookie the server sets. So the redactor learns the request as it went out, and
/// again once the response has been checked and its captures stored, and <see cref="Clean"/> takes out everything it has learned.
/// A secret variable's value becomes its <c>{{name}}</c>, as the API client's export writes it; any other credential becomes
/// <see cref="Redacted"/>.
/// </summary>
public sealed class AgentRedactor
{
    public const string Redacted = "(redacted)";
    // Credentials that are not variables are taken out only from this length on, so that a short one does not take out ordinary text.
    private const int ShortestCredential = 4;
    // A long value is also taken out where only its start shows, from this many characters on, as when it was cut for display.
    private const int Telling = 32;
    private readonly Dictionary<string, string> _replacements = new(StringComparer.Ordinal);
    private List<KeyValuePair<string, string>>? _ordered;

    /// <summary>
    /// Learns the credentials of a request: its secret variables with the values they have now, the sign-in's token, password or key,
    /// the OAuth token, refresh token, client secret and password, the values of credential headers and of rows marked secret, and the
    /// proxy passwords. Call it before sending and again afterwards, when the sender may have renewed a token and captures may have
    /// changed the variables.
    /// </summary>
    public void Learn(ApiRequest request, ApiCollection? collection, IEnumerable<KeyValue>? collectionVariables, IEnumerable<KeyValue>? environmentVariables)
    {
        var variables = new VariableResolver(collectionVariables, environmentVariables);
        var rows = (collectionVariables ?? []).Concat(environmentVariables ?? []).Where(row => row.Enabled && row.Key.Trim().Length > 0).ToList();
        // As the resolver does: a name is secret when any of its rows is, and each row's own value is taken out as well as the one in use.
        var secretNames = rows.Where(row => row.Secret).Select(row => row.Key.Trim()).ToHashSet(StringComparer.Ordinal);
        foreach (var row in rows.Where(row => secretNames.Contains(row.Key.Trim())))
        {
            string placeholder = "{{" + row.Key.Trim() + "}}";
            foreach (var value in new[] { row.Value, variables.TryGet(row.Key.Trim(), out var current) ? current : "" })
            {
                string resolved = variables.Resolve(value);
                foreach (var form in new[] { resolved, resolved.Trim(), resolved.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ').Trim() })
                    if (form.Length > 0) Add(form, placeholder);
            }
        }

        var auth = ApiRequestBuilder.EffectiveAuth(request, collection);
        var values = new List<string> { auth.Token, auth.Password, auth.KeyValue };
        if (auth.OAuth is { } oauth)
        {
            values.AddRange([oauth.ClientSecret, oauth.Password, oauth.Token?.AccessToken ?? "", oauth.Token?.RefreshToken ?? ""]);
            if (oauth.ClientSecret.Length > 0) values.Add(Base64(variables.Resolve(oauth.ClientId) + ":" + variables.Resolve(oauth.ClientSecret)));
        }
        values.AddRange(request.Headers.Where(row => row.Enabled && (row.Secret || IsCredentialHeader(row.Key))).Select(row => row.Value));
        values.AddRange(request.Query.Concat(request.PathParameters).Concat(request.Form).Where(row => row.Enabled && row.Secret && !row.IsFile).Select(row => row.Value));
        values.AddRange([request.Proxy.Password, collection?.Proxy.Password ?? ""]);
        // Basic sign-in goes out as the encoded pair, which is what an echo would show.
        if (auth.Kind == AuthKind.Basic && (auth.UserName.Length > 0 || auth.Password.Length > 0))
            values.Add(Base64(variables.Resolve(auth.UserName) + ":" + variables.Resolve(auth.Password)));
        foreach (var value in values) LearnCredential(variables.Resolve(value));
    }

    /// <summary>
    /// Learns what a send made secret, once it is back and its captures are stored: the request again, whose OAuth token the sender
    /// may have renewed, with the variables as the captures left them; the captured secret values; the cookies.
    /// </summary>
    /// <param name="collectionVariables">The collection's variables as they are now, not as they were copied for the send.</param>
    public void LearnAfterSend(ApiRequest request, ApiCollection? collection, IEnumerable<KeyValue>? collectionVariables, IEnumerable<KeyValue>? environmentVariables,
        ApiResponse? response, IEnumerable<CaptureResult>? captures)
    {
        Learn(request, collection, collectionVariables, environmentVariables);
        if (captures is not null) Learn(captures);
        if (response is not null) Learn(response);
    }

    /// <summary>Learns the values the response's captures took into secret variables, stored or not.</summary>
    public void Learn(IEnumerable<CaptureResult> captures)
    {
        foreach (var capture in captures.Where(capture => capture.Captured && (capture.Secret || capture.Capture.Secret)))
            LearnCredential(capture.Value);
    }

    /// <summary>Learns the cookies the sender holds for the response's address: those the server set, and those that were sent.</summary>
    public void Learn(ApiResponse response)
    {
        foreach (var cookie in response.Cookies) LearnCredential(cookie.Value);
    }

    /// <summary>Learns one more credential, such as the proxy password in Settings.</summary>
    public void LearnCredential(string? value)
    {
        string trimmed = (value ?? "").Trim();
        if (trimmed.Length >= ShortestCredential) Add(trimmed, Redacted);
    }

    public string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text) || _replacements.Count == 0) return text ?? "";
        // Longest first, across everything learned, so that no value is taken out of the middle of a longer one and leaves its rest showing.
        _ordered ??= [.. _replacements.OrderByDescending(pair => pair.Key.Length).ThenBy(pair => pair.Key, StringComparer.Ordinal)];
        foreach (var (value, replacement) in _ordered) text = Replace(text, value, replacement);
        return text;
    }

    /// <summary>The headers "Copy as" leaves out: sign-in, cookies, and any whose name says it holds a key, token, secret or session.</summary>
    public static bool IsCredentialHeader(string name) =>
        name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) || name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)
        || PostmanScripts.LooksSecret(name) || name.Contains("auth", StringComparison.OrdinalIgnoreCase);

    private void Add(string value, string replacement)
    {
        // A value that is both a secret variable's and a credential keeps the variable's name, which says more.
        if (_replacements.TryGetValue(value, out var known) && known != Redacted) return;
        _replacements[value] = replacement;
        _ordered = null;
    }

    private static string Base64(string pair) => Convert.ToBase64String(Encoding.UTF8.GetBytes(pair));

    // Replaces the value, and the start of a long one cut short: any run of its first Telling characters or more.
    private static string Replace(string text, string value, string replacement)
    {
        var probe = value.Length > Telling ? value[..Telling] : value;
        var at = text.IndexOf(probe, StringComparison.Ordinal);
        while (at >= 0)
        {
            var length = probe.Length;
            while (length < value.Length && at + length < text.Length && text[at + length] == value[length]) length++;
            text = string.Concat(text.AsSpan(0, at), replacement, text.AsSpan(at + length));
            at = text.IndexOf(probe, at + replacement.Length, StringComparison.Ordinal);
        }
        return text;
    }
}
