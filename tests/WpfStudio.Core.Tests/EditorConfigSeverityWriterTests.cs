using System.Text;
using WpfStudio.Core.EditorConfig;

namespace WpfStudio.Core.Tests;

public sealed class EditorConfigSeverityWriterTests
{
    [Fact]
    public void ANewFileIsTheRootWithACSharpSection()
    {
        var text = EditorConfigSeverityWriter.Apply((string?)null, "CA1822", "none", newLine: "\n");
        Assert.Equal("root = true\n\n[*.cs]\ndotnet_diagnostic.CA1822.severity = none\n", text);
    }

    [Fact]
    public void AFileWithoutACSharpSectionGetsOneAtTheEnd()
    {
        const string before = "root = true\r\n\r\n[*]\r\nindent_style = space\r\n";
        var after = EditorConfigSeverityWriter.Apply(before, "IDE0005", "warning");
        Assert.Equal(before + "\r\n[*.cs]\r\ndotnet_diagnostic.IDE0005.severity = warning\r\n", after);
    }

    [Fact]
    public void AFileThatEndsWithoutALineBreakIsCompletedBeforeTheSection()
    {
        var after = EditorConfigSeverityWriter.Apply("[*]\nindent_size = 4", "IDE0005", "error");
        Assert.Equal("[*]\nindent_size = 4\n\n[*.cs]\ndotnet_diagnostic.IDE0005.severity = error\n", after);
    }

    [Fact]
    public void TheRuleGoesAtTheEndOfTheExistingSectionNotTheFile()
    {
        const string before = "[*.cs]\ncsharp_style_var_elsewhere = true\n\n# XAML\n[*.xaml]\nindent_size = 2\n";
        var after = EditorConfigSeverityWriter.Apply(before, "CS0168", "suggestion");
        Assert.Equal("[*.cs]\ncsharp_style_var_elsewhere = true\ndotnet_diagnostic.CS0168.severity = suggestion\n\n# XAML\n[*.xaml]\nindent_size = 2\n", after);
    }

    [Fact]
    public void AnExistingRuleIsUpdatedInPlaceRatherThanRepeated()
    {
        const string before = "root = true\r\n[*.{cs,vb}]\r\nDotnet_Diagnostic.CA2007.Severity   =   warning  \r\nother = 1\r\n[*.cs]\r\nx = y\r\n";
        var after = EditorConfigSeverityWriter.Apply(before, "CA2007", "none");
        Assert.Equal("root = true\r\n[*.{cs,vb}]\r\nDotnet_Diagnostic.CA2007.Severity   =   none  \r\nother = 1\r\n[*.cs]\r\nx = y\r\n", after);
        Assert.Equal(after, EditorConfigSeverityWriter.Apply(after, "CA2007", "none"));
    }

    [Fact]
    public void ARuleInASectionForOtherFilesIsLeftAlone()
    {
        const string before = "[*.vb]\ndotnet_diagnostic.CA2007.severity = warning\n";
        var after = EditorConfigSeverityWriter.Apply(before, "CA2007", "none");
        Assert.Equal(before + "\n[*.cs]\ndotnet_diagnostic.CA2007.severity = none\n", after);
    }

    [Fact]
    public void TheLastSectionThatSetsTheRuleIsTheOneChanged()
    {
        const string before = "[*]\ndotnet_diagnostic.X1.severity = error\n[*.cs]\ndotnet_diagnostic.X1.severity = warning\n";
        var after = EditorConfigSeverityWriter.Apply(before, "X1", "silent");
        Assert.Equal("[*]\ndotnet_diagnostic.X1.severity = error\n[*.cs]\ndotnet_diagnostic.X1.severity = silent\n", after);
    }

    [Fact]
    public void ASectionAtTheEndWithoutALineBreakKeepsTheFileEndingThatWay()
    {
        var after = EditorConfigSeverityWriter.Apply("[*.cs]\r\na = b", "X1", "none");
        Assert.Equal("[*.cs]\r\na = b\r\ndotnet_diagnostic.X1.severity = none", after);
    }

    [Fact]
    public void AByteOrderMarkAndTheEncodingAreKept()
    {
        var withMark = new UTF8Encoding(true);
        byte[] before = [.. withMark.GetPreamble(), .. withMark.GetBytes("# Größe\n[*.cs]\na = b\n")];
        var after = EditorConfigSeverityWriter.Apply(before, "X1", "warning");
        Assert.Equal(withMark.GetPreamble(), after[..3]);
        Assert.Equal("# Größe\n[*.cs]\na = b\ndotnet_diagnostic.X1.severity = warning\n", Encoding.UTF8.GetString(after, 3, after.Length - 3));

        var plain = Encoding.UTF8.GetBytes("[*.cs]\na = b\n");
        var written = EditorConfigSeverityWriter.Apply(plain, "X1", "warning");
        Assert.Equal((byte)'[', written[0]);
    }

    [Theory]
    [InlineData("CA1822", "loud")]
    [InlineData("CA1822", "Warning")]
    [InlineData("CA 1822", "none")]
    [InlineData("CA1822\n", "none")]
    [InlineData("", "none")]
    public void IdsAndSeveritiesOutsideTheListAreRefused(string id, string severity) =>
        Assert.Throws<ArgumentException>(() => EditorConfigSeverityWriter.Apply("", id, severity));

    [Theory]
    [InlineData(@"C:\src\Program.cs", "CA1822", true)]
    [InlineData("/src/Program.CS", "IDE0005", true)]
    [InlineData(@"C:\src\MainWindow.xaml", "XAMLBIND001", false)]
    [InlineData(@"C:\src\App.csproj", "NU1701", false)]
    [InlineData(null, "CS0168", false)]
    [InlineData("/src/A.cs", "", false)]
    public void OnlyRulesInCSharpFilesCanBeConfigured(string? path, string id, bool expected) => Assert.Equal(expected, EditorConfigSeverityWriter.IsCSharpRule(path, id));

    [Fact]
    public void TheNearestFileInsideTheSolutionIsChosenOrANewOneAtItsRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio.SeverityWriter", Guid.NewGuid().ToString("N"));
        var project = Path.Combine(root, "src", "App");
        Directory.CreateDirectory(project);
        try
        {
            var file = Path.Combine(project, "Program.cs");
            Assert.Equal((Path.Combine(root, ".editorconfig"), false), EditorConfigSeverityWriter.Target(file, root));
            File.WriteAllText(Path.Combine(root, ".editorconfig"), "root = true\n");
            Assert.Equal((Path.Combine(root, ".editorconfig"), true), EditorConfigSeverityWriter.Target(file, root));
            File.WriteAllText(Path.Combine(root, "src", ".editorconfig"), "[*.cs]\n");
            Assert.Equal((Path.Combine(root, "src", ".editorconfig"), true), EditorConfigSeverityWriter.Target(file, root + Path.DirectorySeparatorChar));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AFileOutsideTheSolutionNeverGetsTheSolutionsFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio.SeverityWriter", Guid.NewGuid().ToString("N"));
        var solution = Path.Combine(root, "Solution");
        var shared = Path.Combine(root, "Shared", "Linked");
        Directory.CreateDirectory(solution);
        Directory.CreateDirectory(shared);
        try
        {
            File.WriteAllText(Path.Combine(solution, ".editorconfig"), "root = true\n");
            var file = Path.Combine(shared, "Linked.cs");
            // The solution's file does not cover the source, so a new one goes beside it, or in its project's folder when that holds it.
            Assert.Equal((Path.Combine(shared, ".editorconfig"), false), EditorConfigSeverityWriter.Target(file, solution));
            Assert.Equal((Path.Combine(root, "Shared", ".editorconfig"), false), EditorConfigSeverityWriter.Target(file, solution, Path.Combine(root, "Shared")));
            Assert.Equal((Path.Combine(shared, ".editorconfig"), false), EditorConfigSeverityWriter.Target(file, solution, solution));
            File.WriteAllText(Path.Combine(root, "Shared", ".editorconfig"), "[*.cs]\n");
            Assert.Equal((Path.Combine(root, "Shared", ".editorconfig"), true), EditorConfigSeverityWriter.Target(file, solution));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
