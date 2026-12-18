using WpfStudio.Contracts;
using WpfStudio.Core.Projects.Dependencies;

namespace WpfStudio.Core.Tests;

/// <summary>
/// Whether a project needs each of its references, from a restore graph and what the compiler says its code uses. The compilations
/// are written by hand here; the language worker's own answer for a restored project is covered in the workspace tests.
/// </summary>
public sealed class ProjectDependenciesUseTests
{
    private const string Packages = "/home/dev/.nuget/packages/";

    private static ProjectDependencyReferenceUse Package(string folder, string asset, bool used, bool xaml = false) =>
        new(Packages + folder + "/" + asset, null, Path.GetFileNameWithoutExtension(asset), used, xaml);

    private static ProjectDependencyReferenceUse Framework(string name) => new("/usr/share/dotnet/packs/Microsoft.NETCore.App.Ref/8.0.0/ref/net8.0/" + name + ".dll", null, name, true);

    private static ProjectDependencyCompilationUse Compilation(params ProjectDependencyReferenceUse[] references) =>
        new("/src/App/App.csproj", null, "C#", 0, null, [Framework("System.Runtime"), .. references]);

    private static DependencyTarget Target() => Assert.Single(ProjectDependenciesAssetsTests.Parse(ProjectDependenciesAssetsTests.Version4).Targets);

    // Everything the fixture's compilation is given, none of it used.
    private static ProjectDependencyReferenceUse[] Nothing(bool library = false) =>
    [
        Package("newtonsoft.json/13.0.3", "lib/net6.0/Newtonsoft.Json.dll", false),
        Package("contoso.core/2.0.0", "lib/net8.0/Contoso.Core.dll", false),
        Package("contoso.shared/1.0.0", "lib/net8.0/Contoso.Shared.dll", false),
        new(null, "/src/Library/Library.csproj", "Library", library),
    ];

    [Fact]
    public void EachReferenceIsUsedUnusedOrCannotTellWithTheReason()
    {
        var findings = DependencyUseClassifier.Classify(Target(), Compilation(
            Package("newtonsoft.json/13.0.3", "lib/net6.0/Newtonsoft.Json.dll", true),
            Package("contoso.core/2.0.0", "lib/net8.0/Contoso.Core.dll", false),
            Package("contoso.shared/1.0.0", "lib/net8.0/Contoso.Shared.dll", false),
            new(null, "/src/Library/Library.csproj", "Library", false)));

        Assert.Equal(DependencyVerdict.Used, findings["Newtonsoft.Json"].Verdict);
        Assert.Equal(DependencyVerdict.CannotTell, findings["Contoso.Analyzers"].Verdict);
        Assert.Contains("analyzers", findings["Contoso.Analyzers"].Reason, StringComparison.Ordinal);
        Assert.Equal(DependencyVerdict.CannotTell, findings["Contoso.Build"].Verdict);
        Assert.Contains("Contoso.Build.targets", findings["Contoso.Build"].Reason, StringComparison.Ordinal);
        Assert.Equal(DependencyVerdict.AppearsUnused, findings["Contoso.Meta"].Verdict);
        Assert.Equal(DependencyVerdict.AppearsUnused, findings["Library"].Verdict);
        // The SDK's own reference is not the project's choice and gets no verdict.
        Assert.False(findings.ContainsKey("Microsoft.NET.ILLink.Tasks"));
    }

    [Fact]
    public void APackageUsedOnlyThroughWhatItBringsInIsUsed()
    {
        var references = Nothing();
        references[1] = references[1] with { Used = true };
        var findings = DependencyUseClassifier.Classify(Target(), Compilation(references));
        Assert.Equal(DependencyVerdict.Used, findings["Contoso.Meta"].Verdict);
        Assert.Contains("Contoso.Core", findings["Contoso.Meta"].Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void APackageTwoReferencesBringInIsJudgedByWhetherTheOtherStays()
    {
        // Contoso.Shared comes through both Contoso.Meta and the Library project. While the project is used, Meta is not needed for it.
        var references = Nothing(library: true);
        references[2] = references[2] with { Used = true };
        var findings = DependencyUseClassifier.Classify(Target(), Compilation(references));
        Assert.Equal(DependencyVerdict.Used, findings["Library"].Verdict);
        Assert.Equal(DependencyVerdict.AppearsUnused, findings["Contoso.Meta"].Verdict);

        // With neither used itself, removing both would lose it: neither can be called unused.
        references = Nothing();
        references[2] = references[2] with { Used = true };
        findings = DependencyUseClassifier.Classify(Target(), Compilation(references));
        Assert.Equal(DependencyVerdict.CannotTell, findings["Contoso.Meta"].Verdict);
        Assert.Equal(DependencyVerdict.CannotTell, findings["Library"].Verdict);
        Assert.Contains("Contoso.Shared", findings["Library"].Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void XamlUseCountsAndUnreadableXamlLeavesItOpen()
    {
        var references = Nothing();
        references[0] = references[0] with { InXaml = true };
        var findings = DependencyUseClassifier.Classify(Target(), Compilation(references) with { XamlFiles = 3 });
        Assert.Equal(DependencyVerdict.Used, findings["Newtonsoft.Json"].Verdict);
        Assert.Contains("XAML", findings["Newtonsoft.Json"].Reason, StringComparison.Ordinal);
        Assert.Contains("XAML", findings["Library"].Reason, StringComparison.Ordinal);

        findings = DependencyUseClassifier.Classify(Target(), Compilation(Nothing()) with { XamlFiles = 3, XamlProblem = "View.xaml is locked." });
        Assert.Equal(DependencyVerdict.CannotTell, findings["Newtonsoft.Json"].Verdict);
        Assert.Contains("View.xaml is locked.", findings["Newtonsoft.Json"].Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ErrorsOrAnotherLanguageLeaveEveryReferenceOpen()
    {
        var broken = DependencyUseClassifier.Classify(Target(), Compilation(Nothing()) with { ErrorCount = 2, FirstError = "CS0246: Foo" });
        Assert.All(broken.Values, finding => Assert.Equal(DependencyVerdict.CannotTell, finding.Verdict));
        Assert.Contains("2 compiler errors", broken["Newtonsoft.Json"].Reason, StringComparison.Ordinal);

        var basic = DependencyUseClassifier.Classify(Target(), Compilation(Nothing()) with { Language = "Visual Basic" });
        Assert.All(basic.Values, finding => Assert.Equal(DependencyVerdict.CannotTell, finding.Verdict));
    }

    [Fact]
    public void AReferenceTheCompilerWasNotGivenCannotBeJudged()
    {
        var references = Nothing().Where(reference => reference.AssemblyName != "Newtonsoft.Json").ToArray();
        var findings = DependencyUseClassifier.Classify(Target(), Compilation(references));
        Assert.Equal(DependencyVerdict.CannotTell, findings["Newtonsoft.Json"].Verdict);
        Assert.Contains("not among the compiler's references", findings["Newtonsoft.Json"].Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowsPathsInTheCompilationMatchTheRestoreGraph()
    {
        var assets = ProjectDependenciesAssetsTests.Parse(ProjectDependenciesAssetsTests.Version3Windows);
        var modern = assets.Targets[0];
        var compilation = new ProjectDependencyCompilationUse(@"C:\src\App\App.csproj", "net8.0-windows", "C#", 0, null,
        [
            new(@"C:\Users\dev\.nuget\packages\Newtonsoft.Json\13.0.3\lib\net6.0\Newtonsoft.Json.dll", null, "Newtonsoft.Json", true),
            new(null, @"c:\SRC\Library\Library.csproj", "Library", false),
        ]);
        var findings = DependencyUseClassifier.Classify(modern, compilation);
        Assert.Equal(DependencyVerdict.Used, findings["Newtonsoft.Json"].Verdict);
        Assert.Equal(DependencyVerdict.AppearsUnused, findings["Library"].Verdict);

        // A project the worker did not load is given as its built assembly, matched by name.
        compilation = compilation with { References = [compilation.References[0], new(@"C:\src\Library\bin\Debug\net8.0-windows\Library.dll", null, "Library", true)] };
        Assert.Equal(DependencyVerdict.Used, DependencyUseClassifier.Classify(modern, compilation)["Library"].Verdict);
    }

    [Fact]
    public void AReportCombinesFrameworksAndSaysWhatIsUsedAnywhere()
    {
        var assets = ProjectDependenciesAssetsTests.Parse(ProjectDependenciesAssetsTests.Version3Windows);
        var report = new ProjectDependencyReport(@"C:\src\App\App.csproj", "App", assets, [
            new("Project", "Library", "1.0.0", ["net8.0-windows", "net472"], @"C:\src\Library\Library.csproj"),
            new("Package", "Newtonsoft.Json", "13.0.3", ["net8.0-windows", "net472"], null),
            new("Package", "System.ValueTuple", "4.5.0", ["net472"], null)]);
        ProjectDependencyCompilationUse Use(string framework, string asset, bool used) => new(@"C:\src\App\App.csproj", framework, "C#", 0, null,
        [
            new(@"C:\Users\dev\.nuget\packages\newtonsoft.json\13.0.3\" + asset, null, "Newtonsoft.Json", used),
            new(null, @"C:\src\Library\Library.csproj", "Library", false),
            new(@"C:\Users\dev\.nuget\packages\system.valuetuple\4.5.0\ref\net47\System.ValueTuple.dll", null, "System.ValueTuple", false),
        ]);
        var checkedReport = ProjectDependencyAnalysis.Check(report, new([Use("net8.0-windows", @"lib\net6.0\Newtonsoft.Json.dll", false), Use("net472", @"lib\net45\Newtonsoft.Json.dll", true)]));
        var json = checkedReport.References.Single(reference => reference.Name == "Newtonsoft.Json");
        Assert.Equal(DependencyVerdict.Used, json.Verdict);
        Assert.StartsWith("net472: ", json.Reason, StringComparison.Ordinal);
        Assert.Equal(DependencyVerdict.AppearsUnused, checkedReport.References.Single(reference => reference.Name == "Library").Verdict);
        // It adds .NET Framework assemblies to the project.
        Assert.Equal(DependencyVerdict.CannotTell, checkedReport.References.Single(reference => reference.Name == "System.ValueTuple").Verdict);
        Assert.True(checkedReport.IsChecked);
        Assert.Equal("1 project, 3 direct references. 1 appears unused, 1 cannot be judged.", ProjectDependencyAnalysis.Summary([checkedReport]));

        // A framework the worker did not compile cannot be called unused.
        var partial = ProjectDependencyAnalysis.Check(report, new([Use("net8.0-windows", @"lib\net6.0\Newtonsoft.Json.dll", false)]));
        Assert.Equal(DependencyVerdict.CannotTell, partial.References.Single(reference => reference.Name == "Library").Verdict);
        Assert.Contains("net472", partial.References.Single(reference => reference.Name == "Library").Reason, StringComparison.Ordinal);

        var unloaded = ProjectDependencyAnalysis.Check(report, new([], "The project is not loaded."));
        Assert.All(unloaded.References, reference => Assert.Equal(DependencyVerdict.CannotTell, reference.Verdict));
        Assert.Equal("The project is not loaded.", unloaded.CheckStatus);
        Assert.Equal("1 project, 3 direct references. 0 appear unused, 3 cannot be judged.", ProjectDependencyAnalysis.Summary([unloaded]));
        Assert.EndsWith("1 project is not checked yet.", ProjectDependencyAnalysis.Summary([report]), StringComparison.Ordinal);
    }

    [Fact]
    public void XamlScanFindsAssembliesPackUrisAndNamespaces()
    {
        var scan = new DependencyXamlScan();
        scan.Add("""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x = 'http://schemas.microsoft.com/winfx/2006/xaml'
                    xmlns:mah="http://metro.mahapps.com/winfx/xaml/controls"
                    xmlns:ctl="clr-namespace:Contoso.Controls;assembly=Contoso.Controls">
              <Window.Resources>
                <ResourceDictionary Source="pack://application:,,,/Contoso.Themes;v1.0.0.0;component/Dark.xaml" />
                <ResourceDictionary Source="/Contoso.Icons;component/Icons.xaml" />
              </Window.Resources>
            </Window>
            """);
        Assert.True(scan.Mentions("contoso.controls", []));
        Assert.True(scan.Mentions("Contoso.Themes", []));
        Assert.True(scan.Mentions("Contoso.Icons", []));
        Assert.True(scan.Mentions("MahApps.Metro", ["http://metro.mahapps.com/winfx/xaml/controls"]));
        Assert.False(scan.Mentions("Contoso", []));
        Assert.False(scan.Mentions("Newtonsoft.Json", ["urn:newtonsoft"]));
    }
}
