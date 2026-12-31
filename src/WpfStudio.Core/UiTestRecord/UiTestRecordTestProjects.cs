using System.Text.RegularExpressions;
using WpfStudio.Contracts;

namespace WpfStudio.Core.UiTestRecord;

/// <summary>The test framework whose attributes and asserts a generated test uses.</summary>
public enum UiTestRecordTestFramework { XUnit, NUnit, MSTest }

/// <summary>What drives the app in a generated test: FlaUI's UIA3 package, or .NET's own System.Windows.Automation.</summary>
public enum UiTestRecordDriver { FlaUI, UiAutomation }

/// <summary>
/// A test project a recorded test can go into. <paramref name="ReferencesFlaUI"/> says it references FlaUI.UIA3;
/// <paramref name="HasWindowsDesktop"/> says it targets Windows with WPF or Windows Forms, which System.Windows.Automation needs.
/// </summary>
public sealed record UiTestRecordTestProject(string Name, string ProjectPath, UiTestRecordTestFramework Framework, bool ReferencesFlaUI,
    bool HasWindowsDesktop, string Namespace)
{
    /// <summary>Whether it runs on .NET Framework.</summary>
    public bool TargetsFramework { get; init; }
}

/// <summary>Finds the solution's test projects and what they use, from their package references and project files. Never changes a project.</summary>
public static class UiTestRecordTestProjects
{
    public const string FlaUIPackage = "FlaUI.UIA3";

    /// <summary>The project as a place for a recorded test, or null when it uses none of xUnit, NUnit or MSTest.</summary>
    /// <param name="projectText">The project file's text, read for what the project model does not carry; null when it could not be read.</param>
    public static UiTestRecordTestProject? Describe(WorkspaceProject project, string? projectText)
    {
        var packages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dependency in project.Dependencies ?? [])
            if (dependency.Kind == "Package") packages.Add(dependency.Name);
        string text = projectText ?? "";
        foreach (Match match in Regex.Matches(text, @"<PackageReference\s+[^>]*?(?:Include|Update)\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            packages.Add(match.Groups[1].Value.Trim());
        bool mstestSdk = Regex.IsMatch(text, @"<Project\s+[^>]*Sdk\s*=\s*""MSTest\.Sdk", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        UiTestRecordTestFramework? framework =
            packages.Any(name => name.Equals("xunit", StringComparison.OrdinalIgnoreCase) || name.StartsWith("xunit.v3", StringComparison.OrdinalIgnoreCase)
                || name.Equals("xunit.core", StringComparison.OrdinalIgnoreCase)) ? UiTestRecordTestFramework.XUnit
            : packages.Contains("NUnit") ? UiTestRecordTestFramework.NUnit
            : mstestSdk || packages.Contains("MSTest") || packages.Contains("MSTest.TestFramework") ? UiTestRecordTestFramework.MSTest
            : null;
        if (framework is null) return null;
        string targets = (project.TargetFramework ?? "") + ";" + (project.TargetFrameworkMoniker ?? "") + ";"
            + string.Join(';', Regex.Matches(text, @"<TargetFrameworks?>([^<]*)</TargetFrameworks?>", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)).Select(match => match.Groups[1].Value));
        bool windows = targets.Contains("-windows", StringComparison.OrdinalIgnoreCase) || targets.Contains("net4", StringComparison.OrdinalIgnoreCase);
        bool desktop = Regex.IsMatch(text, @"<(UseWPF|UseWindowsForms)>\s*true\s*</", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1))
            || (project.Dependencies ?? []).Any(dependency => dependency.Kind == "Framework" && dependency.Name.Equals("Microsoft.WindowsDesktop.App", StringComparison.OrdinalIgnoreCase));
        string? root = Regex.Match(text, @"<RootNamespace>\s*([^<]+?)\s*</RootNamespace>", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)) is { Success: true } named ? named.Groups[1].Value : null;
        return new(project.Name, project.ProjectPath, framework.Value, packages.Contains(FlaUIPackage), windows && desktop,
            UiTestRecordNames.Namespace(root is { Length: > 0 } && !root.Contains('$') ? root : project.AssemblyName ?? project.Name))
        {
            TargetsFramework = project.TargetFramework is { } target && Regex.IsMatch(target, @"^(net4|v4)", RegexOptions.IgnoreCase)
        };
    }

    /// <summary>The program the app's project builds: its apphost next to the output assembly, or the assembly itself when it has none.</summary>
    public static string? AppPath(WorkspaceProject project)
    {
        if (project.OutputPath is not { Length: > 0 } output) return null;
        if (output.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return output;
        string exe = Path.ChangeExtension(output, ".exe");
        return exe;
    }

    /// <summary>Why a recorded test cannot be written to <paramref name="file"/> in the project; null when it can.</summary>
    /// <param name="sources">The project's C# files and their text, for a type of the same name.</param>
    public static string? ClassProblem(string className, string file, IEnumerable<(string Path, string Text)> sources)
    {
        if (File.Exists(file)) return $"{Path.GetFileName(file)} already exists in the project. Choose another class name: the recorder only writes new files.";
        foreach (var (path, text) in sources)
            if (UiTestRecordNames.DeclaresType(text, className)) return $"{Path.GetFileName(path)} already declares a type named {className}. Choose another class name.";
        return null;
    }
}
