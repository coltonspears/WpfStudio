using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using WpfStudio.Core.UiTestRecord;

namespace WpfStudio.Core.Testing;

/// <summary>Where the tests of a type go, and what the new file says.</summary>
public static class TestClassScaffold
{
    /// <summary>The type to be tested. <paramref name="Member"/> is the one the caret is in, which the first test is named after.</summary>
    public sealed record Subject(string Type, string? Namespace, string? Member, string Path, WorkspaceProject Project);

    /// <summary>
    /// The test project for a project: one that references it, and of several the one that is named after it. Null when none does, as a
    /// test in any other could not see the type.
    /// </summary>
    public static UiTestRecordTestProject? ProjectFor(WorkspaceProject tested, IEnumerable<UiTestRecordTestProject> tests, IReadOnlyList<WorkspaceProject> projects)
    {
        bool References(UiTestRecordTestProject test) => projects.Any(project => IsSame(project.ProjectPath, test.ProjectPath)
            && (project.Dependencies ?? []).Any(dependency => dependency.Kind == "Project" && (dependency.Path is { } path ? IsSame(path, tested.ProjectPath) : dependency.Name == tested.Name)));
        return tests.Where(test => !IsSame(test.ProjectPath, tested.ProjectPath) && References(test))
            .OrderByDescending(test => test.Name.StartsWith(tested.Name + ".", StringComparison.OrdinalIgnoreCase))
            .ThenBy(test => test.Name.Length)
            .FirstOrDefault();
    }

    /// <summary>The new file: in the folder that the type's file has in its own project, if the test project has that folder too.</summary>
    /// <param name="folderExists">Whether there is such a folder.</param>
    public static string PathFor(Subject subject, UiTestRecordTestProject project, Func<string, bool> folderExists)
    {
        var root = System.IO.Path.GetDirectoryName(project.ProjectPath)!;
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetRelativePath(System.IO.Path.GetDirectoryName(subject.Project.ProjectPath)!, subject.Path)) ?? "";
        if (folder.StartsWith("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(folder) || !folderExists(System.IO.Path.Combine(root, folder))) folder = "";
        return System.IO.Path.Combine(root, folder, TestClassNames.For(subject.Type) + ".cs");
    }

    /// <summary>The file with one test, which fails until it is written.</summary>
    /// <param name="usingsText">The project file and its files of global usings, for the ones that need no repeating.</param>
    public static string Write(Subject subject, UiTestRecordTestProject project, string path, string usingsText, string newLine)
    {
        var (framework, onClass, onTest) = project.Framework switch
        {
            UiTestRecordTestFramework.NUnit => ("NUnit.Framework", null, "[Test]"),
            UiTestRecordTestFramework.MSTest => ("Microsoft.VisualStudio.TestTools.UnitTesting", "[TestClass]", "[TestMethod]"),
            _ => ("Xunit", (string?)null, "[Fact]"),
        };
        var folder = System.IO.Path.GetRelativePath(System.IO.Path.GetDirectoryName(project.ProjectPath)!, System.IO.Path.GetDirectoryName(path)!);
        var space = folder == "." ? project.Namespace : project.Namespace + "." + string.Join('.', folder.Split('\\', '/').Select(UiTestRecordNames.Namespace));
        List<string> usings = [];
        if (!IsGlobal(framework, usingsText)) usings.Add(framework);
        if (subject.Namespace is { Length: > 0 } needed && space != needed && !space.StartsWith(needed + ".", StringComparison.Ordinal) && !IsGlobal(needed, usingsText)) usings.Add(needed);

        List<string> type = [];
        if (onClass is not null) type.Add(onClass);
        type.Add($"public sealed class {TestClassNames.For(subject.Type)}");
        type.Add("{");
        type.Add("    " + onTest);
        type.Add($"    public void {subject.Member ?? "Test1"}()");
        type.Add("    {");
        type.Add("        throw new System.NotImplementedException();");
        type.Add("    }");
        type.Add("}");

        List<string> lines = [.. usings.Order(StringComparer.Ordinal).Select(name => $"using {name};")];
        if (lines.Count > 0) lines.Add("");
        // .NET Framework projects are compiled as C# 7.3 unless they say otherwise.
        if (project.TargetsFramework)
        {
            lines.Add($"namespace {space}");
            lines.Add("{");
            lines.AddRange(type.Select(line => line.Length == 0 ? line : "    " + line));
            lines.Add("}");
        }
        else
        {
            lines.Add($"namespace {space};");
            lines.Add("");
            lines.AddRange(type);
        }
        return string.Join(newLine, lines) + newLine;
    }

    private static bool IsGlobal(string space, string text) =>
        Regex.IsMatch(text, $@"<Using\s+Include\s*=\s*""{Regex.Escape(space)}""|\bglobal\s+using\s+{Regex.Escape(space)}\s*;", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
