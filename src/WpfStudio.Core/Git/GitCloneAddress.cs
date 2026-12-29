using System.Text.RegularExpressions;

namespace WpfStudio.Core.Git;

/// <summary>The address of a repository to clone, as it is pasted from a browser or typed.</summary>
public static partial class GitCloneAddress
{
    /// <summary>What Git is given: the address without what a browser adds, such as the page of a branch.</summary>
    public static string Normalize(string text)
    {
        var address = text.Trim().Trim('"');
        // "git clone https://…", copied from a readme.
        if (address.StartsWith("git clone ", StringComparison.OrdinalIgnoreCase)) address = address["git clone ".Length..].Trim();
        var page = GitHubPage().Match(address);
        return page.Success ? page.Groups["repository"].Value : address;
    }

    /// <summary>Why this cannot be cloned, or null.</summary>
    public static string? Problem(string text)
    {
        var address = Normalize(text);
        if (address.Length == 0) return "Enter the repository's address";
        if (address.StartsWith('-') || address.Any(char.IsControl)) return "This is not the address of a repository";
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && !uri.IsFile)
            return uri.Scheme is "https" or "http" or "ssh" or "git" ? uri.AbsolutePath.Trim('/').Length > 0 ? null : "The address names a server but no repository" : "Use an https or ssh address";
        if (ScpLike().IsMatch(address) || Path.IsPathFullyQualified(address)) return null;
        return "Enter a whole address, such as https://github.com/owner/repository";
    }

    /// <summary>True for text that is surely meant for a clone, such as what the Code button of GitHub copies.</summary>
    public static bool IsLikely(string? text) =>
        text is { Length: > 0 and < 500 } && !text.Trim().Contains('\n') && Problem(text) is null && !Path.IsPathFullyQualified(text.Trim())
        && (Normalize(text).EndsWith(".git", StringComparison.OrdinalIgnoreCase) || KnownHost().IsMatch(Normalize(text)));

    /// <summary>The folder Git would clone into: the last part of the address, without .git.</summary>
    public static string FolderName(string text)
    {
        var address = Normalize(text).TrimEnd('/', '\\');
        var name = address[(address.LastIndexOfAny(['/', '\\', ':']) + 1)..];
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = Uri.UnescapeDataString(name);
        return string.Concat(name.Select(letter => Path.GetInvalidFileNameChars().Contains(letter) ? '-' : letter)).Trim(' ', '.');
    }

    [GeneratedRegex(@"^(?<repository>https://github\.com/[^/\s]+/[^/\s?#]+)(?:/(?:tree|blob|pull|pulls|issues|actions|wiki|releases)(?:/.*)?|[?#].*)$", RegexOptions.CultureInvariant)]
    private static partial Regex GitHubPage();

    [GeneratedRegex(@"^https://(?:github\.com|gitlab\.com|bitbucket\.org)/[^/\s]+/[^/\s]+/?$|^https://(?:[^/\s]+@)?dev\.azure\.com/.+/_git/[^/\s]+$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex KnownHost();

    // user@host:path, which Git reads as SSH.
    [GeneratedRegex(@"^[^\s@:/\\]+@[^\s:/\\]+:[^\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ScpLike();
}
