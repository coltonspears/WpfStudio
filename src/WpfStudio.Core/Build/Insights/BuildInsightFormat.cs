using System.Globalization;

namespace WpfStudio.Core.Build.Insights;

/// <summary>Durations, shares and names as the timing report shows them.</summary>
public static class BuildInsightFormat
{
    /// <summary>"850 ms", "12.3 s", "2 min 05 s", with the decimal separator of <paramref name="culture"/> (the current culture when null).</summary>
    public static string Duration(TimeSpan time, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (time < TimeSpan.Zero) return "-" + Duration(time.Negate(), culture);
        if (time < TimeSpan.FromSeconds(1)) return string.Format(culture, "{0:0} ms", Math.Round(time.TotalMilliseconds));
        if (time < TimeSpan.FromMinutes(1)) return string.Format(culture, "{0:0.0} s", Math.Floor(time.TotalSeconds * 10) / 10);
        var whole = TimeSpan.FromSeconds(Math.Floor(time.TotalSeconds));
        return string.Format(culture, "{0} min {1:00} s", (int)whole.TotalMinutes, whole.Seconds);
    }

    /// <summary>A change in time with its sign: "+1.2 s", "-300 ms".</summary>
    public static string Change(TimeSpan difference, IFormatProvider? culture = null) =>
        (difference >= TimeSpan.Zero ? "+" : "") + Duration(difference, culture);

    /// <summary>A time that may be only a bound: "≤ 90 ms" for a name a cut list no longer holds.</summary>
    public static string Duration(TimeSpan time, bool atMost, IFormatProvider? culture = null) => (atMost ? "≤ " : "") + Duration(time, culture);

    /// <summary>A change, with "or more" when one side is only a bound and the change shown is the least it can be.</summary>
    public static string Change(BuildInsightChange change, IFormatProvider? culture = null) =>
        Change(change.Difference, culture) + (change.BeforeAtMost || change.NowAtMost ? " or more" : "");

    /// <summary>"64%", rounded; a share below one percent that is not zero reads "&lt;1%".</summary>
    public static string Percent(double share, IFormatProvider? culture = null) =>
        share > 0 && share < 0.005 ? "<1%" : string.Format(culture ?? CultureInfo.CurrentCulture, "{0:0}%", share * 100);

    /// <summary>The file name of a project path without its extension, whichever separator the path uses.</summary>
    public static string ProjectName(string path)
    {
        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    /// <summary>
    /// What a well-known MSBuild target or task does, in plain words, so that the parts of a WPF build are recognisable
    /// in a list of internal names; null for a name without a description.
    /// </summary>
    public static string? Describe(string name) => name switch
    {
        "MarkupCompilePass1" => "XAML markup compilation, first pass",
        "MarkupCompilePass2" => "XAML markup compilation, second pass",
        "GenerateTemporaryTargetAssembly" => "Temporary assembly built for XAML markup compilation",
        "_CompileTemporaryAssembly" => "Compiling the temporary assembly for XAML",
        "ResolveAssemblyReferences" => "Reference resolution",
        "ResolvePackageAssets" => "Reading the packages' assets",
        "ResolveTargetingPackAssets" => "Finding the targeting packs",
        "ResolveProjectReferences" => "Building referenced projects (includes their time)",
        "MSBuild" => "Building other projects (includes their time)",
        "CoreCompile" => "The compiler",
        "Csc" => "The C# compiler",
        "Vbc" => "The Visual Basic compiler",
        "Restore" => "Package restore",
        "_CopyFilesMarkedCopyLocal" => "Copying referenced files",
        "CopyFilesToOutputDirectory" => "Copying the output files",
        "_CopyOutOfDateSourceItemsToOutputDirectory" => "Copying content files",
        "Copy" => "Copying files",
        "GenerateBuildDependencyFile" => "Writing the .deps.json file",
        "GenerateResource" or "CoreResGen" => "Compiling resources (.resx)",
        "Exec" => "Running a command",
        _ => null
    };

    /// <summary>The targets that make up XAML markup compilation, the temporary assembly build included.</summary>
    public static readonly IReadOnlyList<string> MarkupTargets = ["MarkupCompilePass1", "GenerateTemporaryTargetAssembly", "MarkupCompilePass2"];
    /// <summary>The targets that copy files into the output folders.</summary>
    public static readonly IReadOnlyList<string> CopyTargets = ["_CopyFilesMarkedCopyLocal", "CopyFilesToOutputDirectory", "_CopyOutOfDateSourceItemsToOutputDirectory"];
}
