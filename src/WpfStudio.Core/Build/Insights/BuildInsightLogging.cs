namespace WpfStudio.Core.Build.Insights;

/// <summary>
/// The extra MSBuild logging a timed build adds, and nothing else: a second file logger (number 9, so that a file logger
/// the project's own response file turns on is left alone) that writes the normal-verbosity log with MSBuild's
/// performance summary to <c>logPath</c>. A normal build gets none of this.
/// </summary>
public static class BuildInsightLogging
{
    /// <summary>The argument for <c>dotnet build</c> and for Visual Studio's MSBuild alike.</summary>
    public static IReadOnlyList<string> Arguments(string logPath) =>
        [$"-flp9:PerformanceSummary;Verbosity=normal;Encoding=UTF-8;LogFile={logPath}"];

    /// <summary>
    /// The log's headings and messages are read in English, so the timed build runs with an English user interface.
    /// DOTNET_CLI_UI_LANGUAGE is read by the .NET SDK and its MSBuild, VSLANG by Visual Studio's MSBuild. Numbers do not
    /// depend on it: the reader accepts either decimal separator.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Environment { get; } = new Dictionary<string, string>
    {
        ["DOTNET_CLI_UI_LANGUAGE"] = "en",
        ["VSLANG"] = "1033",
    };
}
