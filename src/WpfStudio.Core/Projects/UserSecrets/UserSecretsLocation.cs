namespace WpfStudio.Core.Projects.UserSecrets;

/// <summary>
/// Where a project's user secrets live: <c>secrets.json</c> in a folder named after the project's UserSecretsId, under a
/// root that is outside every repository. The root is the one <c>Microsoft.Extensions.Configuration.UserSecrets</c> and
/// <c>dotnet user-secrets</c> use, so the program reads what is edited here; tests give their own root so they never touch
/// the real folder of the machine they run on.
/// </summary>
public sealed class UserSecretsLocation(string root)
{
    public const string FileName = "secrets.json";

    /// <summary>The folder that holds one folder per UserSecretsId.</summary>
    public string Root { get; } = Path.GetFullPath(root);

    /// <summary>The root this machine's programs use.</summary>
    public static UserSecretsLocation ForThisMachine() =>
        new(DefaultRoot(Environment.GetEnvironmentVariable, folder => Environment.GetFolderPath(folder)));

    /// <summary>
    /// The root as the configuration library finds it: %APPDATA%\Microsoft\UserSecrets when APPDATA is set (Windows),
    /// otherwise ~/.microsoft/usersecrets under HOME, the profile folder, or DOTNET_USER_SECRETS_FALLBACK_DIR.
    /// </summary>
    public static string DefaultRoot(Func<string, string?> environment, Func<Environment.SpecialFolder, string> specialFolder)
    {
        var appData = environment("APPDATA");
        if (!string.IsNullOrEmpty(appData)) return Path.Combine(appData, "Microsoft", "UserSecrets");
        var root = environment("HOME") is { Length: > 0 } home ? home
            : specialFolder(Environment.SpecialFolder.ApplicationData) is { Length: > 0 } data ? data
            : specialFolder(Environment.SpecialFolder.UserProfile) is { Length: > 0 } profile ? profile
            : environment("DOTNET_USER_SECRETS_FALLBACK_DIR");
        if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("The user secrets folder could not be found: neither APPDATA nor HOME is set.");
        return Path.Combine(root, ".microsoft", "usersecrets");
    }

    // The characters Windows refuses in a file name, on every platform: an id must name the same folder wherever the project is built.
    private static readonly char[] PathCharacters = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>
    /// Null when the id can name a folder under the root, otherwise why not. Any plain string is allowed, as the configuration
    /// library allows it, not only a GUID; an id that would reach outside its own folder is refused.
    /// </summary>
    public static string? CheckId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "The UserSecretsId is empty.";
        if (id.Trim() != id) return "The UserSecretsId starts or ends with a space.";
        if (id is "." or ".." || id.EndsWith('.')) return "The UserSecretsId cannot be a dot or end with one.";
        if (id.IndexOfAny(PathCharacters) >= 0 || id.Any(char.IsControl))
            return "The UserSecretsId contains characters that are not allowed in a folder name (such as \\ / : * ? \" < > |).";
        return null;
    }

    /// <summary>The secrets.json of a project with this id; throws for an id that <see cref="CheckId"/> refuses.</summary>
    public string PathFor(string id)
    {
        if (CheckId(id) is { } problem) throw new InvalidOperationException(problem);
        var path = Path.GetFullPath(Path.Combine(Root, id, FileName));
        // Belt and braces: whatever the id, the file stays inside its own folder under the root.
        if (!string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(path)), Path.TrimEndingDirectorySeparator(Root), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The UserSecretsId does not name a folder of its own.");
        return path;
    }
}
