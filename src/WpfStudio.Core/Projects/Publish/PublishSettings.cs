namespace WpfStudio.Core.Projects.Publish;

/// <summary>What happens to the program's debug symbols: the values <c>DebugType</c> takes for a publish.</summary>
public enum PublishDebugSymbols { Separate, Embedded, None }

/// <summary>
/// Everything the Publish dialog chooses, as one value. <see cref="RuntimeIdentifier"/> is empty for portable output (no
/// runtime). <see cref="OutputFolder"/> is the folder as written, relative to the project folder or absolute.
/// </summary>
public sealed record PublishSettings(
    string Configuration,
    string TargetFramework,
    bool SelfContained,
    string RuntimeIdentifier,
    bool SingleFile,
    bool CompressSingleFile,
    bool ReadyToRun,
    bool Trimmed,
    bool IncludeNativeLibraries,
    PublishDebugSymbols DebugSymbols,
    string OutputFolder,
    bool DeleteExistingFiles)
{
    /// <summary>What <c>dotnet publish</c> does with no options: framework-dependent, portable, separate symbols, Release.</summary>
    public static PublishSettings SdkDefaults(string targetFramework) =>
        new("Release", targetFramework, false, "", false, false, false, false, false, PublishDebugSymbols.Separate, "", false);

    public bool IsPortable => RuntimeIdentifier.Length == 0;

    /// <summary>The <c>DebugType</c> value for <paramref name="symbols"/>.</summary>
    public static string DebugTypeOf(PublishDebugSymbols symbols) => symbols switch
    {
        PublishDebugSymbols.Embedded => "embedded",
        PublishDebugSymbols.None => "none",
        _ => "portable",
    };

    /// <summary>The choice a <c>DebugType</c> value stands for; full and pdbonly write a separate file as portable does.</summary>
    public static PublishDebugSymbols? SymbolsOf(string? debugType) => debugType?.Trim().ToLowerInvariant() switch
    {
        "embedded" => PublishDebugSymbols.Embedded,
        "none" => PublishDebugSymbols.None,
        "portable" or "full" or "pdbonly" => PublishDebugSymbols.Separate,
        _ => null,
    };

    /// <summary>
    /// The folder <c>dotnet publish</c> uses when none is given, relative to the project: <c>bin/Release/net8.0-windows/win-x64/publish/</c>,
    /// without the runtime part for portable output.
    /// </summary>
    public static string DefaultOutputFolder(string configuration, string targetFramework, string runtimeIdentifier)
    {
        var parts = new List<string> { "bin", configuration.Length > 0 ? configuration : "Release" };
        if (targetFramework.Length > 0) parts.Add(targetFramework);
        if (runtimeIdentifier.Length > 0) parts.Add(runtimeIdentifier);
        parts.Add("publish");
        return Path.Combine([.. parts]) + Path.DirectorySeparatorChar;
    }

    public string DefaultOutputFolder() => DefaultOutputFolder(Configuration, TargetFramework, RuntimeIdentifier);
}

/// <summary>The target runtimes the dialog offers. Portable is the empty identifier.</summary>
public static class PublishRuntimes
{
    public const string Portable = "";
    public const string WindowsX64 = "win-x64";
    public static IReadOnlyList<string> Windows { get; } = [WindowsX64, "win-x86", "win-arm64"];

    public static string Describe(string runtimeIdentifier) => runtimeIdentifier switch
    {
        Portable => "Portable",
        "win-x64" => "Windows x64",
        "win-x86" => "Windows x86",
        "win-arm64" => "Windows Arm64",
        _ => runtimeIdentifier,
    };
}

/// <summary>What kind of .NET a target framework is, read from its moniker.</summary>
public readonly record struct PublishFramework(bool IsNetFramework, bool IsNetStandard, int Major, int Minor)
{
    /// <summary><c>net48</c> is .NET Framework 4.8, <c>netcoreapp3.1</c> and <c>net8.0-windows</c> are .NET; null for anything else.</summary>
    public static PublishFramework? Parse(string? moniker)
    {
        if (string.IsNullOrWhiteSpace(moniker)) return null;
        var text = moniker.Trim().ToLowerInvariant();
        var dash = text.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0) text = text[..dash];
        if (text.StartsWith("netstandard", StringComparison.Ordinal)) return Version(text["netstandard".Length..]) is { } standard ? new(false, true, standard.Major, standard.Minor) : null;
        if (text.StartsWith("netcoreapp", StringComparison.Ordinal)) return Version(text["netcoreapp".Length..]) is { } core ? new(false, false, core.Major, core.Minor) : null;
        if (!text.StartsWith("net", StringComparison.Ordinal)) return null;
        var rest = text[3..];
        // net5.0 and later carry a dot; net48 and net472 are .NET Framework.
        if (rest.Contains('.', StringComparison.Ordinal)) return Version(rest) is { Major: >= 5 } net ? new(false, false, net.Major, net.Minor) : null;
        return rest.Length is 2 or 3 && rest.All(char.IsAsciiDigit) ? new(true, false, rest[0] - '0', rest[1] - '0') : null;
    }

    private static (int Major, int Minor)? Version(string text)
    {
        var parts = text.Split('.');
        return parts.Length >= 1 && int.TryParse(parts[0], out var major) ? (major, parts.Length > 1 && int.TryParse(parts[1], out var minor) ? minor : 0) : null;
    }

    /// <summary>.NET (Core) at least <paramref name="major"/>.</summary>
    public bool IsNetAtLeast(int major) => !IsNetFramework && !IsNetStandard && Major >= major;
}
