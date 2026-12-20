namespace WpfStudio.Core.Net;

/// <summary>
/// The proxy in Settings › Network as the variables command line tools read, for the terminals and coding agent sessions
/// WpfStudio starts, so npm, pip, curl, git over https, dotnet and the agents' own requests go where WpfStudio's go.
/// Only the upper-case names are set: Windows reads variable names without regard to case, so <c>http_proxy</c> is the same variable.
/// </summary>
/// <param name="Variables">HTTP_PROXY, HTTPS_PROXY and NO_PROXY, or none of them.</param>
/// <param name="Notes">What could not be passed and why, a sentence or two each, for Settings.</param>
public sealed record ProxyEnvironment(IReadOnlyDictionary<string, string> Variables, IReadOnlyList<string> Notes)
{
    public const string HttpProxy = "HTTP_PROXY", HttpsProxy = "HTTPS_PROXY", NoProxy = "NO_PROXY";

    /// <summary>The address Windows is asked about in System mode: a public HTTPS server of the kind agents call.</summary>
    public static Uri SystemProbe { get; } = new("https://api.anthropic.com/");

    /// <summary>Nothing to pass and nothing to say. Shared, so it cannot be changed.</summary>
    public static ProxyEnvironment Empty { get; } = new(System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty, []);

    private static readonly string[] Loopback = ["localhost", "127.0.0.1", "::1"];
    // On Windows the lower-case names are the same variables; elsewhere a tool may have set either.
    private static readonly string[] InheritedNames = [HttpProxy, HttpsProxy, "http_proxy", "https_proxy"];
    private static readonly char[] BypassSeparators = [';', ',', ' ', '\n', '\r', '\t'];
    private static readonly char[] NoProxySeparators = [',', ' ', ';'];

    /// <summary>
    /// What a terminal or agent session started now gets.
    /// <list type="bullet">
    /// <item>Manual: the server as <c>http://host:port</c> (its own scheme when it has one) in both proxy variables, with the user
    /// name and password percent-encoded into it unless the Windows user signs in; the bypass list in NO_PROXY's form.</item>
    /// <item>System: nothing when WpfStudio itself was started with HTTP_PROXY or HTTPS_PROXY, which every program it starts
    /// inherits; otherwise the proxy Windows uses for <see cref="SystemProbe"/>, unless that is a direct connection.</item>
    /// <item>None, or a manual address that is not valid: nothing.</item>
    /// </list>
    /// </summary>
    /// <param name="readVariable">Reads a variable of WpfStudio's own environment.</param>
    /// <param name="resolveSystemProxy">
    /// The proxy Windows uses for an address, or null for a direct connection. Null to collect only the notes, as Settings
    /// does: asking can take seconds while an automatic configuration script is downloaded.
    /// </param>
    public static ProxyEnvironment For(ProxyConfiguration configuration, Func<string, string?> readVariable, Func<Uri, Uri?>? resolveSystemProxy)
    {
        var inherited = InheritedNames.Any(name => !string.IsNullOrWhiteSpace(readVariable(name)));
        switch (configuration.Mode)
        {
            case ProxyMode.None:
                return inherited
                    ? new(Empty.Variables, ["WpfStudio was started with HTTP_PROXY or HTTPS_PROXY set, and terminals and agents still inherit them, although WpfStudio's own requests go direct."])
                    : Empty;
            case ProxyMode.Manual:
            {
                if (!ProxyConfiguration.TryParseAddress(configuration.Address, out var address, out _))
                    return new(Empty.Variables, ["The proxy server's address is not valid, so terminals and agents get no proxy from here until it is fixed."]);
                var notes = new List<string>();
                var url = Url(address!, UserInfo(configuration, notes));
                var noProxy = NoProxyFromBypass(configuration.Bypass, configuration.BypassLocalAddresses, notes);
                return new(ProxyVariables(url, noProxy), notes);
            }
            default:
            {
                if (inherited) return new(Empty.Variables, ["WpfStudio was started with HTTP_PROXY or HTTPS_PROXY set, so terminals and agents keep those and get nothing from here."]);
                var notes = new List<string>();
                var userInfo = UserInfo(configuration, notes);
                notes.Add($"Windows is asked which proxy it uses for {SystemProbe.Host} as each terminal or agent starts. An automatic configuration script can choose another for other hosts, but only that one answer is passed, and Windows' list of hosts that skip the proxy is not.");
                if (resolveSystemProxy is null) return new(Empty.Variables, notes);
                Uri? proxy;
                try
                {
                    proxy = resolveSystemProxy(SystemProbe);
                }
                catch (Exception exception)
                {
                    notes.Add("Windows' proxy could not be read (" + exception.Message + "), so none is passed.");
                    return new(Empty.Variables, notes);
                }
                if (proxy is not { IsAbsoluteUri: true } || !IsProxyScheme(proxy.Scheme) || SameServer(proxy, SystemProbe)) return new(Empty.Variables, notes);
                // Windows sends local addresses direct; a variable WpfStudio was started with keeps its hosts.
                var noProxy = Join(Split(readVariable(NoProxy)).Concat(Loopback));
                return new(ProxyVariables(Url(proxy, userInfo), noProxy), notes);
            }
        }
    }

    /// <summary>
    /// What a program this process starts now gets: this process's own environment, and Windows' proxy as HttpClient reads
    /// it. Can take seconds in System mode, so not on the UI thread.
    /// </summary>
    public static ProxyEnvironment ForThisProcess(ProxyConfiguration configuration) => For(configuration, Environment.GetEnvironmentVariable, SystemProxy);

    /// <summary>The proxy Windows uses for <paramref name="destination"/>, or null for a direct connection.</summary>
    public static Uri? SystemProxy(Uri destination)
    {
        var proxy = HttpClient.DefaultProxy;
        return proxy.IsBypassed(destination) ? null : proxy.GetProxy(destination);
    }

    /// <summary>
    /// <paramref name="variables"/> with <paramref name="host"/> added to NO_PROXY when they send requests through a proxy and
    /// NO_PROXY does not name it yet. For a server on this computer, such as WpfStudio's MCP server, which a proxy elsewhere
    /// cannot reach and should never see a token for.
    /// </summary>
    public static IReadOnlyDictionary<string, string> WithDirectHost(IReadOnlyDictionary<string, string> variables, string host)
    {
        host = host.Trim().Trim('[', ']');
        if (host.Length == 0 || !(Has(variables, HttpProxy) || Has(variables, HttpsProxy))) return variables;
        var existing = Split(Get(variables, NoProxy));
        if (existing.Contains(host, StringComparer.OrdinalIgnoreCase)) return variables;
        var result = Copy(variables);
        result[NoProxy] = Join(existing.Append(host));
        return result;
    }

    /// <summary>
    /// The variables for a program: <paramref name="shared"/> with <paramref name="own"/> set over them, so a task's own
    /// values win. Null when neither has any and <paramref name="own"/> is null, which leaves the program WpfStudio's environment as it is.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? Merge(IReadOnlyDictionary<string, string>? shared, IReadOnlyDictionary<string, string>? own)
    {
        if (shared is not { Count: > 0 }) return own;
        if (own is not { Count: > 0 }) return shared;
        var merged = Copy(shared);
        foreach (var (name, value) in own) merged[name] = value;
        return merged;
    }

    /// <summary>
    /// One entry of a Windows bypass list as NO_PROXY writes it, or null when NO_PROXY cannot say it. <c>*.corp.example.com</c>
    /// becomes <c>.corp.example.com</c>; a scheme is dropped, since NO_PROXY applies to every one; <c>host:port</c> and plain
    /// hosts stay. Other wildcards (<c>10.*</c>) and <c>&lt;local&gt;</c> have no NO_PROXY form. Most tools match a NO_PROXY
    /// name and its subdomains, a little wider than Windows' whole-host match.
    /// </summary>
    public static string? NoProxyEntry(string text)
    {
        var item = text.Trim();
        if (item.Length == 0 || item.StartsWith('<')) return null;
        var schemeEnd = item.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd > 0) item = item[(schemeEnd + 3)..];
        item = item.TrimEnd('/');
        string? port = null;
        // A port follows the last colon, unless the host is an IPv6 literal without brackets, as ProxyBypassList reads it.
        var colon = item.LastIndexOf(':');
        var singleColon = colon > 0 && item.IndexOf(':', StringComparison.Ordinal) == colon;
        var afterBracket = item.StartsWith('[') && colon > item.IndexOf(']', StringComparison.Ordinal);
        if (singleColon || afterBracket)
        {
            port = item[(colon + 1)..];
            item = item[..colon];
        }
        if (port is "*" or "") port = null;
        else if (port is not null && !port.All(char.IsAsciiDigit)) return null;
        var host = item.Trim('[', ']');
        if (host.Length == 0) return null;
        if (host == "*") return port is null ? "*" : null;
        if (host.StartsWith("*.", StringComparison.Ordinal)) host = host[1..];
        if (host.Contains('*', StringComparison.Ordinal) || host == ".") return null;
        return port is null ? host : (host.Contains(':', StringComparison.Ordinal) ? "[" + host + "]" : host) + ":" + port;
    }

    private static string NoProxyFromBypass(string bypass, bool bypassLocal, List<string> notes)
    {
        var entries = new List<string>();
        var dropped = new List<string>();
        foreach (var raw in bypass.Split(BypassSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (NoProxyEntry(raw) is { } entry) entries.Add(entry);
            else dropped.Add(raw.Trim());
        }
        if (bypassLocal) entries.AddRange(Loopback);
        if (dropped.Count > 0)
            notes.Add("Left out of NO_PROXY, because command line tools cannot read " + (dropped.Count == 1 ? "it: " : "them: ") + string.Join(", ", dropped)
                + ". Terminals and agents send requests for " + (dropped.Count == 1 ? "it" : "those hosts") + " through the proxy.");
        return Join(entries);
    }

    /// <summary>The user name and password as a URL's user information, percent-encoded; null keeps what the address itself holds.</summary>
    private static string? UserInfo(ProxyConfiguration configuration, List<string> notes)
    {
        if (configuration.UseDefaultCredentials)
        {
            notes.Add("Signing in as the Windows user (NTLM or Kerberos) cannot be passed in a variable, so a program that cannot do that by itself reaches the proxy without signing in.");
            return null;
        }
        var user = configuration.UserName.Trim();
        if (user.Length == 0) return null;
        return Uri.EscapeDataString(user) + (configuration.Password.Length > 0 ? ":" + Uri.EscapeDataString(configuration.Password) : "");
    }

    /// <summary>The proxy as tools read it, always with its port: curl takes a proxy without one to be on port 1080.</summary>
    private static string Url(Uri proxy, string? userInfo)
    {
        userInfo ??= proxy.UserInfo;
        return proxy.Scheme + "://" + (userInfo.Length > 0 ? userInfo + "@" : "") + proxy.GetComponents(UriComponents.HostAndPort, UriFormat.UriEscaped);
    }

    // NO_PROXY is set even when empty, so one WpfStudio was started with (NO_PROXY=* sends everything direct) does not
    // outlast a proxy chosen in Settings.
    private static Dictionary<string, string> ProxyVariables(string url, string noProxy) =>
        new(StringComparer.OrdinalIgnoreCase) { [HttpProxy] = url, [HttpsProxy] = url, [NoProxy] = noProxy };

    private static bool IsProxyScheme(string scheme) => scheme is "http" or "https" or "socks4" or "socks4a" or "socks5";

    // Some resolvers answer a direct connection with the address itself rather than null.
    private static bool SameServer(Uri proxy, Uri destination) =>
        string.Equals(proxy.IdnHost, destination.IdnHost, StringComparison.OrdinalIgnoreCase) && proxy.Port == destination.Port;

    private static string[] Split(string? list) => (list ?? "").Split(NoProxySeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static string Join(IEnumerable<string> entries) => string.Join(",", entries.Distinct(StringComparer.OrdinalIgnoreCase));

    private static bool Has(IReadOnlyDictionary<string, string> variables, string name) => Get(variables, name) is { Length: > 0 };

    private static string? Get(IReadOnlyDictionary<string, string> variables, string name) =>
        variables.TryGetValue(name, out var value) ? value : variables.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static Dictionary<string, string> Copy(IReadOnlyDictionary<string, string> variables)
    {
        var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in variables) copy[name] = value;
        return copy;
    }
}
