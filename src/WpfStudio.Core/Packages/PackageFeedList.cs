using System.Text.RegularExpressions;

namespace WpfStudio.Core.Packages;

/// <param name="ConfigFile">The nuget.config that defines it, when the config chain was read; null when unknown.</param>
public sealed record PackageFeedSource(string Name, string Address, bool Enabled, string? ConfigFile = null)
{
    public bool IsFolder => !PackageFeedSearch.IsHttp(Address);
}

/// <summary>Reads <c>dotnet nuget list source</c> in either format: Detailed (a numbered name with [Enabled] or [Disabled], then the address) or Short (E or D, then the address).</summary>
public static partial class PackageFeedList
{
    public static IReadOnlyList<PackageFeedSource> Parse(string output)
    {
        var sources = new List<PackageFeedSource>();
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < lines.Length; i++)
        {
            if (DetailedRegex().Match(lines[i]) is { Success: true } detailed)
            {
                // The address is the next line that is not itself a numbered entry.
                if (i + 1 >= lines.Length || DetailedRegex().IsMatch(lines[i + 1])) continue;
                var address = lines[++i].Trim();
                if (address.Length == 0) continue;
                sources.Add(new(detailed.Groups["name"].Value.Trim(), address, !detailed.Groups["state"].Value.Contains("Disabled", StringComparison.OrdinalIgnoreCase)));
            }
            else if (ShortRegex().Match(lines[i]) is { Success: true } brief)
            {
                var address = brief.Groups["address"].Value.Trim();
                if (address.Length == 0) continue;
                // The short format has no names; nuget.org is the one source everyone recognises by name.
                sources.Add(new(address.Contains("api.nuget.org", StringComparison.OrdinalIgnoreCase) ? "nuget.org" : address, address,
                    !brief.Groups["flags"].Value.Contains('D', StringComparison.Ordinal)));
            }
        }
        // Every named source is kept, even two that share an address (layered nuget.config files can define one feed under two names,
        // one of them disabled): the Sources tab must show both. Browse drops repeated addresses itself, after keeping the enabled ones.
        return [.. sources.Distinct()];
    }

    /// <summary>The sources with the config file each comes from, as the config chain says.</summary>
    public static IReadOnlyList<PackageFeedSource> WithFiles(IReadOnlyList<PackageFeedSource> sources, PackageFeedConfigChain chain) =>
        [.. sources.Select(source => source with { ConfigFile = chain.SourceFiles.GetValueOrDefault(source.Name) })];

    // ------------------------------------------------------------------ checks for a new source, as the user types

    /// <summary>Why a new source cannot have this name; null when it can.</summary>
    public static string? NameProblem(string? name, IEnumerable<string> existing)
    {
        var text = name?.Trim() ?? "";
        if (text.Length == 0) return "Enter a name for the source.";
        if (text.StartsWith('-')) return "A source name cannot start with a hyphen.";
        if (text.Any(char.IsControl)) return "A source name cannot hold line breaks or tabs.";
        if (existing.Any(other => other.Equals(text, StringComparison.OrdinalIgnoreCase))) return $"A source named {text} already exists. Choose another name.";
        return null;
    }

    /// <summary>
    /// Checks an address: an https URL is fine, an http URL is allowed with a warning, a folder must exist. A network folder is not
    /// checked (that can wait on the network), and an address with a user name or password in it is refused: those go in their own boxes.
    /// </summary>
    public static PackageFeedAddressCheck CheckAddress(string? address, Func<string, bool> folderExists)
    {
        var text = address?.Trim() ?? "";
        if (text.Length == 0) return new("Enter the source's address: an https URL or a folder.", null);
        if (text.StartsWith('-')) return new("An address cannot start with a hyphen.", null);
        if (IsNetworkPath(text)) return new(null, "Network folders are not checked here. Make sure the share is reachable when you restore.");
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            if (uri.UserInfo.Length > 0) return new("Remove the user name and password from the address, and enter them in the boxes below.", null);
            return uri.Scheme == "http"
                ? new(null, "NuGet refuses http sources unless allowInsecureConnections is set for them in nuget.config. Use https if the feed offers it.")
                : new(null, null);
        }
        if (text.Contains("://", StringComparison.Ordinal)) return new("Enter an https URL or a folder path.", null);
        if (!IsFullPath(text)) return new("Enter a full folder path, or an https URL.", null);
        return folderExists(text) ? new(null, null) : new("This folder does not exist. Choose an existing folder with Browse….", null);
    }

    /// <summary>A user name and a password go together, and only with an http source.</summary>
    public static string? CredentialProblem(string? address, string? userName, bool hasPassword)
    {
        var user = userName?.Trim() ?? "";
        if (user.Length == 0 && !hasPassword) return null;
        if (!PackageFeedSearch.IsHttp(address ?? "")) return "A folder source takes no user name or password.";
        if (user.Length == 0) return "Enter the user name that goes with the password or token.";
        if (user.StartsWith('-')) return "A user name cannot start with a hyphen.";
        if (!hasPassword) return "Enter the password or token for this user name.";
        return null;
    }

    private static bool IsNetworkPath(string text) => text.StartsWith(@"\\", StringComparison.Ordinal) || text.StartsWith("//", StringComparison.Ordinal);

    /// <summary>A rooted path on this machine: C:\Packages, or /packages where the root is a slash.</summary>
    private static bool IsFullPath(string text) => DrivePathRegex().IsMatch(text) || (text.StartsWith('/') && Path.DirectorySeparatorChar == '/');

    [GeneratedRegex(@"^\s*\d+\.\s+(?<name>.+?)\s+\[(?<state>[^\]]+)\]\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex DetailedRegex();

    [GeneratedRegex(@"^\s*(?<flags>[EDM]{1,3})\s+(?<address>\S.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortRegex();

    [GeneratedRegex(@"^[A-Za-z]:[\\/]", RegexOptions.CultureInvariant)]
    private static partial Regex DrivePathRegex();
}

/// <param name="Problem">Why the address cannot be saved; null when it can.</param>
/// <param name="Warning">Something to know about an address that can be saved.</param>
public sealed record PackageFeedAddressCheck(string? Problem, string? Warning);

/// <summary>The <c>dotnet nuget … source</c> command lines. Every value is one argument; nothing is joined into a string a shell would split.</summary>
public static class PackageFeedCommand
{
    public static IReadOnlyList<string> List() => ["nuget", "list", "source", "--format", "Detailed"];
    public static IReadOnlyList<string> Enable(string name, string? configFile) => Named("enable", name, configFile);
    public static IReadOnlyList<string> Disable(string name, string? configFile) => Named("disable", name, configFile);
    public static IReadOnlyList<string> Remove(string name, string? configFile) => Named("remove", name, configFile);

    /// <summary>
    /// Adds a source. The password goes to the SDK, which encrypts it on Windows; it is never stored in clear text by asking for
    /// <c>--store-password-in-clear-text</c>.
    /// </summary>
    public static IReadOnlyList<string> Add(string name, string address, string? configFile, string? userName, string? password)
    {
        Check(name);
        Check(address);
        List<string> args = ["nuget", "add", "source", address.Trim(), "--name", name.Trim()];
        if (!string.IsNullOrWhiteSpace(configFile)) args.AddRange(["--configfile", configFile]);
        if (!string.IsNullOrWhiteSpace(userName))
        {
            Check(userName);
            args.AddRange(["--username", userName.Trim()]);
            if (!string.IsNullOrEmpty(password)) args.AddRange(["--password", password]);
        }
        return args;
    }

    /// <summary>Restores one project with <c>--interactive</c>, which lets a credential provider ask the user to sign in.</summary>
    public static IReadOnlyList<string> SignIn(string projectPath) => ["restore", projectPath, "--interactive"];

    /// <summary>The command as the user may see it: quoted where needed, and the value after <c>--password</c> shown as ***.</summary>
    public static string Display(IReadOnlyList<string> args)
    {
        var shown = new List<string>(args.Count);
        for (var i = 0; i < args.Count; i++)
            shown.Add(i > 0 && args[i - 1] == "--password" ? "***" : args[i].Length == 0 || args[i].Any(c => char.IsWhiteSpace(c) || c == '"') ? '"' + args[i].Replace("\"", "\\\"", StringComparison.Ordinal) + '"' : args[i]);
        return "dotnet " + string.Join(" ", shown);
    }

    /// <summary>Replaces every occurrence of <paramref name="secret"/> in a command's output, in case an error repeats what it was given.</summary>
    public static string Scrub(string text, string? secret) =>
        string.IsNullOrEmpty(secret) || text.Length == 0 ? text : text.Replace(secret, "***", StringComparison.Ordinal);

    private static IReadOnlyList<string> Named(string verb, string name, string? configFile)
    {
        Check(name);
        List<string> args = ["nuget", verb, "source", name];
        if (!string.IsNullOrWhiteSpace(configFile)) args.AddRange(["--configfile", configFile]);
        return args;
    }

    private static void Check(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.TrimStart().StartsWith('-')) throw new ArgumentException("A source name, address or user name cannot be empty or start with a hyphen.");
    }
}
