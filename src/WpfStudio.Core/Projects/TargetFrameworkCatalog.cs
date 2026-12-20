namespace WpfStudio.Core.Projects;

/// <summary>
/// The choices for framework-dependent properties, built from what is installed: an SDK of major version N builds for
/// net5.0 up to netN.0, and .NET Framework targeting packs decide which net4x versions a legacy project can use.
/// </summary>
public static class TargetFrameworkCatalog
{
    /// <summary>.NET Framework versions in the order they are offered, newest first.</summary>
    private static readonly string[] FrameworkVersions = ["4.8.1", "4.8", "4.7.2", "4.7.1", "4.7", "4.6.2", "4.6.1", "4.6", "4.5.2"];

    /// <summary>The C# version each SDK major version brings: the newest a project built with that SDK can ask for.</summary>
    private static readonly (int Sdk, int CSharp)[] LanguageBySdk = [(5, 9), (6, 10), (7, 11), (8, 12), (9, 13), (10, 14)];

    public static IReadOnlyList<string> Split(string value) =>
        value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public static string Join(IEnumerable<string> frameworks) => string.Join(";", frameworks);

    /// <summary>True for a framework moniker that targets Windows, such as net8.0-windows or net8.0-windows10.0.19041.0.</summary>
    public static bool IsWindows(string? frameworks) => frameworks != null
        && Split(frameworks).Any(framework => framework.Contains("-windows", StringComparison.OrdinalIgnoreCase));

    /// <summary>The highest SDK major version among <c>dotnet --list-sdks</c> versions, or null when none parse.</summary>
    public static int? NewestSdk(IEnumerable<string> sdkVersions) => sdkVersions
        .Select(version => int.TryParse(version.Split('.')[0], out var major) ? major : (int?)null).Max();

    /// <summary>
    /// The target frameworks to offer an SDK-style project: for each .NET version the installed SDKs can build, the
    /// Windows variant (WPF needs it) and the plain one, newest first; then .NET Framework versions with an installed
    /// targeting pack (the SDK can also fetch reference assemblies as a package, so a typed one is accepted too) and
    /// .NET Standard. Without SDK information the list covers every supported .NET version.
    /// </summary>
    public static IReadOnlyList<string> SdkFrameworks(IEnumerable<string> sdkVersions, IEnumerable<string> frameworkPacks)
    {
        var newest = NewestSdk(sdkVersions) ?? 10;
        var list = new List<string>();
        for (var major = newest; major >= 5; major--)
        {
            list.Add($"net{major}.0-windows");
            list.Add($"net{major}.0");
        }
        var packs = new HashSet<string>(frameworkPacks.Select(NormalizePack), StringComparer.OrdinalIgnoreCase);
        list.AddRange(FrameworkVersions.Where(packs.Contains).Select(version => "net" + version.Replace(".", "", StringComparison.Ordinal)));
        list.AddRange(["netstandard2.1", "netstandard2.0"]);
        return list;
    }

    /// <summary>The .NET Framework versions to offer a legacy project, as its TargetFrameworkVersion writes them: installed packs first, the rest after.</summary>
    public static IReadOnlyList<string> LegacyFrameworkVersions(IEnumerable<string> frameworkPacks)
    {
        var packs = new HashSet<string>(frameworkPacks.Select(NormalizePack), StringComparer.OrdinalIgnoreCase);
        return [.. FrameworkVersions.Where(packs.Contains).Concat(FrameworkVersions.Where(version => !packs.Contains(version))).Select(version => "v" + version)];
    }

    /// <summary>The .NET Framework targeting packs installed in a Reference Assemblies folder: the names of its v4.x subfolders.</summary>
    public static IReadOnlyList<string> FindFrameworkPacks(string referenceAssembliesFolder)
    {
        try
        {
            return Directory.Exists(referenceAssembliesFolder)
                ? [.. Directory.EnumerateDirectories(referenceAssembliesFolder, "v4.*").Select(path => NormalizePack(Path.GetFileName(path)))]
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string NormalizePack(string version) => version.TrimStart('v', 'V');

    /// <summary>LangVersion choices the newest installed SDK understands: the keywords, then numbered versions up to the SDK's own.</summary>
    public static IReadOnlyList<string> LanguageVersions(IEnumerable<string> sdkVersions)
    {
        var sdk = NewestSdk(sdkVersions);
        var newest = sdk is { } major ? LanguageBySdk.Where(pair => pair.Sdk <= major).Select(pair => pair.CSharp).DefaultIfEmpty(9).Max() : LanguageBySdk[^1].CSharp;
        if (sdk > LanguageBySdk[^1].Sdk) newest += sdk.Value - LanguageBySdk[^1].Sdk;
        var list = new List<string> { "latest", "latestMajor", "preview", "7.3" };
        for (var version = 8; version <= newest; version++) list.Add(version + ".0");
        return list;
    }

    /// <summary>Windows versions a -windows project can declare as its minimum, as SupportedOSPlatformVersion and TargetPlatformMinVersion take them.</summary>
    public static IReadOnlyList<string> WindowsVersions { get; } = ["7.0", "8.0", "10.0.17763.0", "10.0.19041.0", "10.0.20348.0", "10.0.22000.0", "10.0.22621.0", "10.0.26100.0"];
}
