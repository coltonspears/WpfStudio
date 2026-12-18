using System.Text.RegularExpressions;

namespace WpfStudio.Core.Scratchpad;

/// <summary>The outcome of <see cref="ScratchpadProjects.Toggle"/>: the new text and a sentence for the status bar.</summary>
public sealed record ScratchpadProjectChange(string Text, string Status, bool Added);

/// <summary>
/// Referencing a project of the open solution from a scratchpad with <c>#:project</c>. A scratchpad builds for <c>net10.0</c>,
/// which cannot reference a project that targets Windows; for one that does (every WPF project), the scratchpad also gets
/// <c>#:property TargetFramework=</c> with the project's own Windows framework, so both build for the same platform.
/// </summary>
public static partial class ScratchpadProjects
{
    private const string TargetFrameworkProperty = "TargetFramework";

    [GeneratedRegex(@"<TargetFrameworks?>\s*(?<value>[^<]+?)\s*</TargetFrameworks?>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FrameworksElement();

    // net8.0-windows, net10.0-windows10.0.19041.0: the version is what decides between several Windows frameworks.
    [GeneratedRegex(@"^net(?<major>\d+)\.(?<minor>\d+)-windows", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WindowsFramework();

    /// <summary>The path a <c>#:project</c> line in <paramref name="scratchpadFile"/> uses: relative when it can be, absolute across drives.</summary>
    public static string RelativePath(string scratchpadFile, string projectPath) =>
        Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(scratchpadFile))!, Path.GetFullPath(projectPath));

    /// <summary>
    /// The frameworks a project builds for: <paramref name="evaluated"/> (the language service's reading) when it has one, otherwise
    /// the <c>TargetFramework</c> or <c>TargetFrameworks</c> written in the project file.
    /// </summary>
    public static IReadOnlyList<string> Frameworks(string? evaluated, string? projectText)
    {
        if (!string.IsNullOrWhiteSpace(evaluated)) return Split(evaluated);
        var match = FrameworksElement().Match(projectText ?? "");
        return match.Success ? Split(match.Groups["value"].Value) : [];
    }

    /// <summary>The newest Windows framework among <paramref name="frameworks"/> (net8.0-windows), or null when the project does not target Windows.</summary>
    public static string? WindowsTarget(IReadOnlyList<string> frameworks) => frameworks
        .Select(framework => (framework, match: WindowsFramework().Match(framework))).Where(pair => pair.match.Success)
        .OrderByDescending(pair => int.Parse(pair.match.Groups["major"].Value, System.Globalization.CultureInfo.InvariantCulture))
        .ThenByDescending(pair => int.Parse(pair.match.Groups["minor"].Value, System.Globalization.CultureInfo.InvariantCulture))
        .Select(pair => pair.framework).FirstOrDefault();

    /// <summary>True for a .NET Framework moniker (net48, net472, net35), which a .NET 10 program cannot reference.</summary>
    public static bool IsNetFramework(string framework) => Regex.IsMatch(framework.Trim(), @"^net[1-4]\d*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Adds the reference to <paramref name="projectPath"/>, or removes it when it is there. Adding to a project that targets
    /// Windows also sets the scratchpad's target framework; removing takes that line away again when it still names the
    /// project's framework and no other <c>#:project</c> is left, since another Windows project may need it. Throws <see cref="InvalidOperationException"/> with a sentence for the user when the project cannot be referenced.
    /// </summary>
    public static ScratchpadProjectChange Toggle(string text, string scratchpadFile, string projectPath, string projectName, IReadOnlyList<string> frameworks, bool isSdkStyle = true)
    {
        var path = RelativePath(scratchpadFile, projectPath);
        var windows = WindowsTarget(frameworks);
        if (ScratchpadDirectives.HasProject(text, path))
        {
            var removed = ScratchpadDirectives.RemoveProject(text, path);
            // Another reference may be a Windows project that needs the same framework; the line stays while any reference does.
            var othersRemain = ScratchpadDirectives.Read(removed).Any(directive => directive.Kind == ScratchpadDirectiveKind.Project);
            if (windows is not null && !othersRemain && string.Equals(ScratchpadDirectives.Property(removed, TargetFrameworkProperty), windows, StringComparison.OrdinalIgnoreCase))
                removed = ScratchpadDirectives.RemoveProperty(removed, TargetFrameworkProperty);
            return new(removed, $"Removed the reference to {projectName}", false);
        }
        if (!isSdkStyle || (frameworks.Count > 0 && frameworks.All(IsNetFramework)))
            throw new InvalidOperationException($"{projectName} targets .NET Framework. A scratchpad runs on .NET 10 and can reference only .NET (SDK-style) projects.");
        var added = ScratchpadDirectives.AddProject(text, path);
        if (windows is null) return new(added, $"The scratchpad now references {projectName}", true);
        added = ScratchpadDirectives.SetProperty(added, TargetFrameworkProperty, windows);
        return new(added, $"The scratchpad now references {projectName} and builds for {windows}, as it does", true);
    }

    private static string[] Split(string frameworks) => frameworks.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
