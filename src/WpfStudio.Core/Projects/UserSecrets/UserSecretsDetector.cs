using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Projects.UserSecrets;

/// <summary>
/// Decides whether a configuration value in a file of the repository looks like a secret that belongs in user secrets. The
/// rules, in order:
/// <list type="number">
/// <item>A placeholder is never a secret: an empty or blank value, <c>&lt;your key&gt;</c>, <c>{key}</c>, <c>${VAR}</c>, <c>%VAR%</c>,
/// <c>changeme</c>, <c>todo</c>, <c>placeholder</c>, <c>your-api-key</c>, a run of <c>x</c> or <c>*</c>, and the like.</item>
/// <item>A value that holds a credential is a secret, whatever its key: a connection string with <c>Password=</c>, <c>Pwd=</c>,
/// <c>AccountKey=</c>, <c>SharedAccessKey=</c> or <c>SharedAccessSignature=</c> set to something that is not a placeholder, or a
/// URL with a user name and password (<c>amqp://user:pass@host</c>).</item>
/// <item>A value that looks like a long random token is a secret: at least 32 characters of letters, digits and <c>+/=_-.~</c>
/// with no spaces, both letters and digits, varied enough to be random (at least 3.5 bits per character), and not a GUID; or
/// at least 20 such characters starting with a well-known key prefix (<c>sk-</c>, <c>ghp_</c>, <c>github_pat_</c>, <c>xoxb-</c>, <c>AKIA</c>, <c>AIza</c>).</item>
/// <item>A key whose last part names a secret is a secret: it contains password, passwd, pwd, passphrase, secret, token, apikey,
/// api_key, accesskey or privatekey (case, '_', '-' and '.' ignored), unless the value is a number, true or false, a duration
/// like <c>00:30:00</c>, or a URL without credentials (<c>TokenEndpoint</c>). A connection string (a key that contains
/// connectionstring, or any key under <c>ConnectionStrings</c>) is judged by rule 2 only: one that uses Windows
/// authentication or a local file holds no secret.</item>
/// </list>
/// </summary>
public static partial class UserSecretsDetector
{
    private static readonly string[] SecretNames = ["password", "passwd", "pwd", "passphrase", "secret", "token", "apikey", "accesskey", "privatekey"];
    private static readonly string[] TokenPrefixes = ["sk-", "sk_", "pk_live_", "rk_live_", "ghp_", "gho_", "ghs_", "github_pat_", "xoxb-", "xoxp-", "AKIA", "AIza", "glpat-"];

    private static readonly HashSet<string> PlaceholderWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "changeme", "change-me", "change_me", "change me", "todo", "tbd", "placeholder", "replaceme", "replace-me", "replace_me",
        "null", "none", "n/a", "na", "secret", "password", "token", "key", "apikey", "api-key", "api_key", "dummy", "example", "test", "sample", "default",
    };

    /// <summary>Why the value looks like a secret, in a few words that name no part of the value; null when it does not.</summary>
    public static string? Reason(string key, string value)
    {
        if (IsPlaceholder(value)) return null;
        var trimmed = value.Trim();
        if (CredentialPart().Match(trimmed) is { Success: true } part && !IsPlaceholder(part.Groups["value"].Value))
            return "Its value is a connection string with a password or key";
        if (UrlCredentials().Match(trimmed) is { Success: true } url && !IsPlaceholder(url.Groups["password"].Value))
            return "Its value is a URL with a user name and password";
        if (LooksLikeToken(trimmed)) return "Its value looks like a long random key or token";
        var name = Simplify(key.Split(':')[^1]);
        var connectionString = Simplify(key).Contains("connectionstring", StringComparison.Ordinal) || key.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase);
        if (connectionString || IsPlainSetting(trimmed)) return null;
        foreach (var word in SecretNames)
            if (name.Contains(word, StringComparison.Ordinal)) return $"Its name contains '{word}'";
        return null;
    }

    /// <summary>True for a value that stands in for a secret rather than being one.</summary>
    public static bool IsPlaceholder(string value)
    {
        var text = value.Trim().Trim('"', '\'').Trim();
        if (text.Length == 0) return true;
        if ((text[0] == '<' && text[^1] == '>') || (text[0] == '{' && text[^1] == '}') || (text[0] == '[' && text[^1] == ']')) return true;
        if ((text.StartsWith("${", StringComparison.Ordinal) && text[^1] == '}') || (text.StartsWith("$(", StringComparison.Ordinal) && text[^1] == ')')
            || (text.Length > 2 && text[0] == '%' && text[^1] == '%')) return true;
        if (PlaceholderWords.Contains(text)) return true;
        var lower = text.ToLowerInvariant();
        if (lower.StartsWith("your", StringComparison.Ordinal) || lower.StartsWith("enter", StringComparison.Ordinal) || lower.StartsWith("insert", StringComparison.Ordinal)
            || lower.Contains("changeme", StringComparison.Ordinal) || lower.Contains("placeholder", StringComparison.Ordinal) || lower.Contains("replace", StringComparison.Ordinal)
            || lower.Contains("_here", StringComparison.Ordinal) || lower.Contains("-here", StringComparison.Ordinal) || lower.Contains(" here", StringComparison.Ordinal))
            return true;
        return text.All(c => c is 'x' or 'X' or '*' or '.' or '#' or '-' or '_' or '?');
    }

    private static string Simplify(string name) => new([.. name.ToLowerInvariant().Where(c => c is not ('_' or '-' or '.' or ' '))]);

    /// <summary>A number, a boolean, a duration or a URL without credentials: a setting about a secret, not the secret.</summary>
    private static bool IsPlainSetting(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) || bool.TryParse(value, out _)
        || TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out _)
        || (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0);

    private static bool LooksLikeToken(string value)
    {
        if (value.Length < 20 || value.Length > 4096 || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '_' or '-' or '.' or '~')) return false;
        if (TokenPrefixes.Any(prefix => value.StartsWith(prefix, StringComparison.Ordinal))) return true;
        if (value.Length < 32 || Guid.TryParseExact(value, "D", out _)) return false;
        if (!value.Any(char.IsAsciiLetter) || !value.Any(char.IsAsciiDigit)) return false;
        return Entropy(value) >= 3.5;
    }

    /// <summary>Shannon entropy in bits per character: about 3 for words and names, 4 to 6 for random keys.</summary>
    public static double Entropy(string value)
    {
        if (value.Length == 0) return 0;
        var counts = new Dictionary<char, int>();
        foreach (var c in value) counts[c] = counts.GetValueOrDefault(c) + 1;
        double entropy = 0;
        foreach (var count in counts.Values)
        {
            var p = (double)count / value.Length;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
    }

    [GeneratedRegex(@"(?:^|;)\s*(?:password|pwd|accountkey|sharedaccesskey|sharedaccesssignature)\s*=\s*(?<value>[^;]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialPart();

    [GeneratedRegex(@"^[a-z][a-z0-9+.\-]*://[^/\s:@]+:(?<password>[^/\s@]+)@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlCredentials();
}
