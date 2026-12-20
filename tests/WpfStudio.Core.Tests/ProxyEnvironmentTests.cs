using System.Text.Json;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Net;

namespace WpfStudio.Core.Tests;

/// <summary>The proxy in Settings › Network as the variables terminals and coding agents get.</summary>
public sealed class ProxyEnvironmentTests
{
    private static readonly Func<string, string?> NoVariables = _ => null;
    private static readonly Func<Uri, Uri?> NeverAsked = destination => throw new InvalidOperationException("Windows was asked for " + destination);

    private static Func<string, string?> Inherited(params (string Name, string Value)[] variables)
    {
        // Windows reads variable names without regard to case.
        var map = variables.ToDictionary(variable => variable.Name, variable => variable.Value, StringComparer.OrdinalIgnoreCase);
        return name => map.GetValueOrDefault(name);
    }

    private static ProxyConfiguration Manual(string address, string bypass = "", bool local = true) => new(ProxyMode.Manual, address, bypass, local);

    // Built at run time from harmless parts: a literal would read as a leaked credential to secret scanners.
    private static string AwkwardWord() => string.Concat("a", ":", "b", "@", "c", "/", "d", "#", "e", "%", "f", " ", "g", "?", "h");
    private const string AwkwardWordEncoded = "a%3Ab%40c%2Fd%23e%25f%20g%3Fh";

    // ---- manual ----

    [Fact]
    public void AManualProxyGoesInBothVariablesWithItsPortAndTheBypassListInNoProxy()
    {
        var result = ProxyEnvironment.For(Manual("proxy.corp.example.com:3128", "*.corp.example.com; build-server:8080, intranet;10.*; <local>"), NoVariables, NeverAsked);

        Assert.Equal("http://proxy.corp.example.com:3128", result.Variables[ProxyEnvironment.HttpProxy]);
        Assert.Equal("http://proxy.corp.example.com:3128", result.Variables[ProxyEnvironment.HttpsProxy]);
        Assert.Equal(".corp.example.com,build-server:8080,intranet,localhost,127.0.0.1,::1", result.Variables[ProxyEnvironment.NoProxy]);
        Assert.Equal(3, result.Variables.Count);
        // What could not go in NO_PROXY is named, so the user knows those hosts take the proxy in a terminal.
        var note = Assert.Single(result.Notes);
        Assert.Contains("10.*, <local>", note, StringComparison.Ordinal);
        Assert.Contains("NO_PROXY", note, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAddressKeepsItsSchemeAndAlwaysNamesItsPort()
    {
        string Url(string address) => ProxyEnvironment.For(Manual(address), NoVariables, NeverAsked).Variables[ProxyEnvironment.HttpProxy];

        // curl takes a proxy without a port to be on 1080; WpfStudio reads it as the scheme's own port.
        Assert.Equal("http://proxy.example.com:80", Url("proxy.example.com"));
        Assert.Equal("https://proxy.example.com:8443", Url(" https://proxy.example.com:8443/ "));
        Assert.Equal("socks5://10.0.0.5:1080", Url("socks5://10.0.0.5:1080"));
        Assert.Equal("http://[fd00::5]:3128", Url("http://[fd00::5]:3128"));
    }

    [Fact]
    public void WithoutLocalAddressesAndWithoutABypassListNoProxyIsSetEmpty()
    {
        var result = ProxyEnvironment.For(Manual("proxy:3128", local: false), NoVariables, NeverAsked);

        Assert.Equal(3, result.Variables.Count);
        Assert.Equal("", result.Variables[ProxyEnvironment.NoProxy]);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void AManualProxyReplacesTheNoProxyWpfStudioWasStartedWith()
    {
        // Left out, an inherited NO_PROXY=* would send everything direct although Settings names a proxy and skips nothing.
        Func<string, string?> startedWith = name => name == ProxyEnvironment.NoProxy ? "*" : null;

        Assert.Equal("", ProxyEnvironment.For(Manual("proxy:3128", local: false), startedWith, NeverAsked).Variables[ProxyEnvironment.NoProxy]);
        Assert.Equal("intranet", ProxyEnvironment.For(Manual("proxy:3128", "intranet", local: false), startedWith, NeverAsked).Variables[ProxyEnvironment.NoProxy]);
    }

    [Fact]
    public void AUserNameAndPasswordArePercentEncodedIntoTheAddress()
    {
        var word = AwkwardWord();
        var configuration = Manual("proxy:3128") with { UserName = @" CORP\ada lovelace ", Password = word };

        var url = ProxyEnvironment.For(configuration, NoVariables, NeverAsked).Variables[ProxyEnvironment.HttpProxy];

        Assert.Equal("http://CORP%5Cada%20lovelace:" + AwkwardWordEncoded + "@proxy:3128", url);
        // A tool reading the variable gets the same server and, once decoded, the same user name and password.
        var parsed = new Uri(url);
        Assert.Equal(("proxy", 3128), (parsed.Host, parsed.Port));
        var separator = parsed.UserInfo.IndexOf(':', StringComparison.Ordinal);
        Assert.Equal(@"CORP\ada lovelace", Uri.UnescapeDataString(parsed.UserInfo[..separator]));
        Assert.Equal(word, Uri.UnescapeDataString(parsed.UserInfo[(separator + 1)..]));
        Assert.Equal(url, ProxyEnvironment.For(configuration, NoVariables, NeverAsked).Variables[ProxyEnvironment.HttpsProxy]);
    }

    [Fact]
    public void AUserNameWithoutAPasswordGoesAloneAndNoUserNameKeepsTheAddressAsItIs()
    {
        Assert.Equal("http://ada@proxy:3128", ProxyEnvironment.For(Manual("proxy:3128") with { UserName = "ada" }, NoVariables, NeverAsked).Variables[ProxyEnvironment.HttpProxy]);
        Assert.Equal("http://proxy:3128", ProxyEnvironment.For(Manual("proxy:3128") with { Password = AwkwardWord() }, NoVariables, NeverAsked).Variables[ProxyEnvironment.HttpProxy]);
    }

    [Fact]
    public void SigningInAsTheWindowsUserCannotBePassedAndSaysSo()
    {
        var configuration = Manual("proxy:3128") with { UseDefaultCredentials = true, UserName = "ada", Password = AwkwardWord() };

        var result = ProxyEnvironment.For(configuration, NoVariables, NeverAsked);

        Assert.Equal("http://proxy:3128", result.Variables[ProxyEnvironment.HttpProxy]);
        Assert.Contains("NTLM or Kerberos", Assert.Single(result.Notes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a proxy://")]
    [InlineData("ftp://proxy:21")]
    [InlineData("http://proxy:3128/path")]
    public void AnAddressThatIsNotValidPassesNothing(string address)
    {
        var result = ProxyEnvironment.For(Manual(address, "*.corp.example.com"), NoVariables, NeverAsked);

        Assert.Empty(result.Variables);
        Assert.Contains("not valid", Assert.Single(result.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public void AManualProxyReplacesVariablesWpfStudioWasStartedWith()
    {
        var result = ProxyEnvironment.For(Manual("proxy:3128"), Inherited(("https_proxy", "http://old:1")), NeverAsked);

        Assert.Equal("http://proxy:3128", result.Variables[ProxyEnvironment.HttpsProxy]);
        Assert.Empty(result.Notes);
    }

    // ---- no proxy ----

    [Fact]
    public void NoProxyPassesNothingAndSaysWhenTerminalsStillInheritOne()
    {
        var none = new ProxyConfiguration(ProxyMode.None);

        Assert.Same(ProxyEnvironment.Empty, ProxyEnvironment.For(none, NoVariables, NeverAsked));

        var inherited = ProxyEnvironment.For(none, Inherited(("HTTP_PROXY", "http://old:1")), NeverAsked);
        Assert.Empty(inherited.Variables);
        Assert.Contains("inherit", Assert.Single(inherited.Notes), StringComparison.Ordinal);
    }

    // ---- system ----

    [Fact]
    public void TheSystemProxyIsLeftToVariablesWpfStudioWasStartedWith()
    {
        foreach (var name in (string[])["HTTP_PROXY", "HTTPS_PROXY", "http_proxy", "https_proxy"])
        {
            var result = ProxyEnvironment.For(ProxyConfiguration.SystemDefault, Inherited((name, "http://inherited:8080")), NeverAsked);
            Assert.Empty(result.Variables);
            Assert.Contains("keep those", Assert.Single(result.Notes), StringComparison.Ordinal);
        }
        // An empty variable is no proxy, so Windows is asked.
        var asked = 0;
        ProxyEnvironment.For(ProxyConfiguration.SystemDefault, Inherited(("HTTP_PROXY", " ")), _ =>
        {
            asked++;
            return null;
        });
        Assert.Equal(1, asked);
    }

    [Fact]
    public void TheProxyWindowsChoosesIsPassedWithLocalAddressesGoingDirect()
    {
        var asked = new List<Uri>();
        var result = ProxyEnvironment.For(ProxyConfiguration.SystemDefault, Inherited(("NO_PROXY", "build-server, .corp.example.com,localhost")),
            destination =>
            {
                asked.Add(destination);
                return new Uri("http://wpad-proxy.corp.example.com:8080/");
            });

        Assert.Equal([ProxyEnvironment.SystemProbe], asked);
        Assert.Equal("http://wpad-proxy.corp.example.com:8080", result.Variables[ProxyEnvironment.HttpProxy]);
        Assert.Equal("http://wpad-proxy.corp.example.com:8080", result.Variables[ProxyEnvironment.HttpsProxy]);
        // Hosts WpfStudio's own NO_PROXY named are kept; loopback is added once.
        Assert.Equal("build-server,.corp.example.com,localhost,127.0.0.1,::1", result.Variables[ProxyEnvironment.NoProxy]);
        // An automatic configuration script answers per host: the note says only one answer is passed.
        Assert.Contains("automatic configuration script", Assert.Single(result.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSystemProxyCarriesTheUserNameAndPasswordFromSettings()
    {
        var configuration = ProxyConfiguration.SystemDefault with { UserName = "ada", Password = AwkwardWord() };

        var result = ProxyEnvironment.For(configuration, NoVariables, _ => new Uri("http://proxy:8080/"));

        Assert.Equal("http://ada:" + AwkwardWordEncoded + "@proxy:8080", result.Variables[ProxyEnvironment.HttpProxy]);
    }

    [Fact]
    public void ADirectConnectionOrAnAnswerThatIsNoProxyPassesNothing()
    {
        Uri?[] answers = [null, ProxyEnvironment.SystemProbe, new Uri("https://API.ANTHROPIC.COM:443/"), new Uri("ftp://proxy:21/"), new Uri("/relative", UriKind.Relative)];
        foreach (var answer in answers)
        {
            var result = ProxyEnvironment.For(ProxyConfiguration.SystemDefault, NoVariables, _ => answer);
            Assert.Empty(result.Variables);
            // The caveat stays: a script that sends this host direct may send others through a proxy.
            Assert.Single(result.Notes);
        }
    }

    [Fact]
    public void WhenWindowsCannotBeAskedNothingIsPassedAndTheReasonIsShown()
    {
        var failed = ProxyEnvironment.For(ProxyConfiguration.SystemDefault, NoVariables, _ => throw new InvalidOperationException("WinHTTP said no"));
        Assert.Empty(failed.Variables);
        Assert.Contains(failed.Notes, note => note.Contains("WinHTTP said no", StringComparison.Ordinal));

        // Settings collects only the notes, without asking Windows.
        var notesOnly = ProxyEnvironment.For(ProxyConfiguration.SystemDefault with { UseDefaultCredentials = true }, NoVariables, resolveSystemProxy: null);
        Assert.Empty(notesOnly.Variables);
        Assert.Equal(2, notesOnly.Notes.Count);
        Assert.Contains("NTLM or Kerberos", notesOnly.Notes[0], StringComparison.Ordinal);
        Assert.Contains(ProxyEnvironment.SystemProbe.Host, notesOnly.Notes[1], StringComparison.Ordinal);
    }

    // ---- settings ----

    [Fact]
    public void SettingsSavedBeforeTheTickExistedTurnItOn()
    {
        Assert.True(JsonSerializer.Deserialize<StudioSettings>("""{ "Network": { "ProxyMode": 2, "ProxyAddress": "proxy:3128" } }""")!.Network.PassProxyToTerminals);
        Assert.False(JsonSerializer.Deserialize<StudioSettings>("""{ "Network": { "PassProxyToTerminals": false } }""")!.Network.PassProxyToTerminals);
        Assert.True(new StudioSettings().Network.PassProxyToTerminals);
    }

    // ---- bypass entries ----

    [Theory]
    [InlineData("*.corp.example.com", ".corp.example.com")]
    [InlineData(".corp.example.com", ".corp.example.com")]
    [InlineData("build-server:8080", "build-server:8080")]
    [InlineData("  intranet  ", "intranet")]
    [InlineData("http://intranet/", "intranet")]
    [InlineData("https://*.corp.example.com:443", ".corp.example.com:443")]
    [InlineData("host:*", "host")]
    [InlineData("192.168.1.5", "192.168.1.5")]
    [InlineData("::1", "::1")]
    [InlineData("[fd00::5]", "fd00::5")]
    [InlineData("[fd00::5]:8080", "[fd00::5]:8080")]
    [InlineData("*", "*")]
    [InlineData("10.*", null)]
    [InlineData("192.168.*.*", null)]
    [InlineData("*corp.example.com", null)]
    [InlineData("*.*.example.com", null)]
    [InlineData("intranet*", null)]
    [InlineData("*:8080", null)]
    [InlineData("<local>", null)]
    [InlineData("<-loopback>", null)]
    [InlineData("host:port", null)]
    [InlineData("*.", null)]
    public void ABypassEntryBecomesWhatNoProxyReads(string entry, string? expected) => Assert.Equal(expected, ProxyEnvironment.NoProxyEntry(entry));

    [Fact]
    public void TheSameHostIsListedOnce()
    {
        var result = ProxyEnvironment.For(Manual("proxy:3128", "localhost; LOCALHOST; *.example.com; .example.com"), NoVariables, NeverAsked);
        Assert.Equal("localhost,.example.com,127.0.0.1,::1", result.Variables[ProxyEnvironment.NoProxy]);
    }

    // ---- a host on this computer, and a task's own variables ----

    [Fact]
    public void AServerOnThisComputerIsAddedToNoProxyOnlyWhenAProxyIsUsed()
    {
        var proxied = ProxyEnvironment.For(Manual("proxy:3128", "intranet", local: false), NoVariables, NeverAsked).Variables;

        var withServer = ProxyEnvironment.WithDirectHost(proxied, "127.0.0.1");
        Assert.Equal("intranet,127.0.0.1", withServer[ProxyEnvironment.NoProxy]);
        Assert.Equal("intranet", proxied[ProxyEnvironment.NoProxy]);
        Assert.Same(withServer, ProxyEnvironment.WithDirectHost(withServer, "127.0.0.1"));
        Assert.Equal("127.0.0.1", ProxyEnvironment.WithDirectHost(ProxyEnvironment.For(Manual("proxy:3128", local: false), NoVariables, NeverAsked).Variables, "[127.0.0.1]")[ProxyEnvironment.NoProxy]);

        var unrelated = new Dictionary<string, string> { ["OTHER"] = "1" };
        Assert.Same(unrelated, ProxyEnvironment.WithDirectHost(unrelated, "127.0.0.1"));
    }

    [Fact]
    public void ATasksOwnVariablesWinOverTheSharedOnes()
    {
        var shared = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["HTTP_PROXY"] = "http://shared:1", ["NO_PROXY"] = "shared" };
        var own = new Dictionary<string, string> { ["no_proxy"] = "own", ["TASK_MODE"] = "Release" };

        var merged = ProxyEnvironment.Merge(shared, own)!;

        Assert.Equal(3, merged.Count);
        Assert.Equal(("http://shared:1", "own", "Release"), (merged["HTTP_PROXY"], merged["NO_PROXY"], merged["TASK_MODE"]));
        Assert.Equal("shared", shared["NO_PROXY"]);
        Assert.Same(own, ProxyEnvironment.Merge(null, own));
        Assert.Same(own, ProxyEnvironment.Merge(new Dictionary<string, string>(), own));
        Assert.Same(shared, ProxyEnvironment.Merge(shared, null));
        Assert.Null(ProxyEnvironment.Merge(null, null));
    }

    // ---- coding agents ----

    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\wpfstudio-agents" : "/wpfstudio-agents";
    private const string Url = "http://127.0.0.1:47631/mcp";

    private static AgentLaunch Launch(string agentId, bool connected, IReadOnlyDictionary<string, string>? proxy)
    {
        var agent = AgentCatalog.BuiltIn.Single(agent => agent.Id == agentId);
        // A placeholder: the connection's token is never checked here.
        var connection = connected ? new AgentConnection(Url, "token-" + Guid.NewGuid().ToString("N")[..6], Path.Combine(Root, "data", "mcp.json")) : null;
        return AgentCommandLine.Create(agent, Path.Combine(Root, "bin", agent.Command + ".exe"), Path.Combine(Root, "app"), connection, Path.Combine(Root, "cmd.exe"), Path.Combine(Root, "home"), proxy);
    }

    [Fact]
    public void AnAgentSessionGetsTheProxyAndReachesWpfStudiosServerDirect()
    {
        var proxy = ProxyEnvironment.For(Manual("proxy:3128", "*.corp.example.com", local: false), NoVariables, NeverAsked).Variables;

        // Claude Code reads the server from its file and gets no server variables, but still the proxy.
        var claude = Launch(AgentCatalog.ClaudeCode, connected: true, proxy).Environment;
        Assert.Equal(["HTTPS_PROXY", "HTTP_PROXY", "NO_PROXY"], claude.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("http://proxy:3128", claude["HTTP_PROXY"]);
        // Local addresses were not skipped in Settings, but the server on this computer still is.
        Assert.Equal(".corp.example.com,127.0.0.1", claude["NO_PROXY"]);

        // Codex gets both the proxy and the server's variables.
        var codex = Launch(AgentCatalog.Codex, connected: true, proxy).Environment;
        Assert.Equal(5, codex.Count);
        Assert.Equal(Url, codex[AgentCatalog.UrlVariable]);

        // Not connected: the proxy as Settings gave it.
        Assert.Equal(".corp.example.com", Launch(AgentCatalog.ClaudeCode, connected: false, proxy).Environment["NO_PROXY"]);
        // No proxy: as before.
        Assert.Empty(Launch(AgentCatalog.ClaudeCode, connected: true, ProxyEnvironment.Empty.Variables).Environment);
        Assert.Empty(Launch(AgentCatalog.ClaudeCode, connected: true, null).Environment);
    }

    [Fact]
    public void TheServersOwnVariablesWinAClash()
    {
        var proxy = new Dictionary<string, string> { [AgentCatalog.UrlVariable] = "http://elsewhere/", ["HTTP_PROXY"] = "http://proxy:3128" };

        var codex = Launch(AgentCatalog.Codex, connected: true, proxy).Environment;

        Assert.Equal(Url, codex[AgentCatalog.UrlVariable]);
        Assert.Equal("127.0.0.1", codex["NO_PROXY"]);
    }
}
