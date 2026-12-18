namespace WpfStudio.Core.ChoiceInputs;

/// <summary>
/// An environment variable the .NET runtime or host reads, offered by name with what it does, and the values it takes when
/// they are a known few (an environment name, or 0 and 1 for a switch).
/// </summary>
public sealed record ChoiceInputVariable(string Name, string Description, IReadOnlyList<string>? Values = null)
{
    public override string ToString() => Name;
}

/// <summary>
/// The environment variable names a launch profile's dropdown suggests, and what makes a typed name unusable. Any other
/// name can still be typed: the list only saves looking up the spelling of the common ones.
/// </summary>
public static class ChoiceInputEnvironment
{
    private static readonly string[] Environments = ["Development", "Staging", "Production"], Switch = ["0", "1"];

    public static IReadOnlyList<ChoiceInputVariable> WellKnown { get; } =
    [
        new("DOTNET_ENVIRONMENT", "The environment the .NET host reads: Development, Staging or Production", Environments),
        new("ASPNETCORE_ENVIRONMENT", "The environment ASP.NET Core reads: Development, Staging or Production", Environments),
        new("ASPNETCORE_URLS", "The addresses an ASP.NET Core program listens on, such as http://localhost:5000", ["http://localhost:5000", "https://localhost:5001;http://localhost:5000"]),
        new("DOTNET_gcServer", "1 uses the server garbage collector", Switch),
        new("DOTNET_GCHeapHardLimit", "The most memory the garbage collected heap may use, in hexadecimal bytes"),
        new("DOTNET_TieredCompilation", "0 compiles each method fully the first time it runs", Switch),
        new("DOTNET_TieredPGO", "0 turns off profile-guided optimization", Switch),
        new("DOTNET_ReadyToRun", "0 ignores precompiled code, so every method is compiled at run time", Switch),
        new("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "1 runs without culture data, as if every culture were the invariant one", Switch),
        new("DOTNET_DbgEnableMiniDump", "1 writes a dump when the program crashes", Switch),
        new("DOTNET_DbgMiniDumpName", "The path of the dump written when the program crashes"),
        new("DOTNET_EnableEventPipe", "1 records an EventPipe trace from the start", Switch),
    ];

    /// <summary>
    /// The values the value box suggests for a variable: the environments for DOTNET_ENVIRONMENT and ASPNETCORE_ENVIRONMENT,
    /// 0 and 1 for a switch. Empty for any other name, whose value is free text. Names are compared as Windows does, without
    /// regard to case.
    /// </summary>
    public static IReadOnlyList<string> ValuesFor(string? name)
    {
        var trimmed = (name ?? "").Trim();
        return WellKnown.FirstOrDefault(variable => string.Equals(variable.Name, trimmed, StringComparison.OrdinalIgnoreCase))?.Values ?? [];
    }

    /// <summary>
    /// Why a variable row cannot be saved as typed, as a sentence; null when it can. An empty row is fine (it is left out),
    /// but a value without a name would be dropped without a word, so it is named here.
    /// </summary>
    public static string? Problem(string? name, string? value)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) return string.IsNullOrEmpty(value) ? null : $"The value “{Shorten(value!)}” has no variable name, so it would not be saved. Name it or remove the row.";
        if (trimmed.Contains('=', StringComparison.Ordinal)) return $"“{trimmed}” cannot be a variable name: Windows ends a name at =. Put the part after = in the value.";
        if (trimmed.Any(char.IsControl)) return $"“{Shorten(trimmed)}” has a tab or another control character, which a variable name cannot hold.";
        return null;
    }

    private static string Shorten(string text) => text.Length > 24 ? text[..24] + "…" : text;
}
