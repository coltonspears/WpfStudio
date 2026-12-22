using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

/// <summary>Telling Microsoft.Testing.Platform projects from VSTest ones, finding settings files, and keeping a setup.</summary>
public sealed class TestRunSetupProjectTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-RunSetup-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private static Dictionary<string, string> Properties(params (string Name, string Value)[] values) => values.ToDictionary(value => value.Name, value => value.Value, StringComparer.OrdinalIgnoreCase);

    // Each set of properties is what MSBuild evaluated for a real project of that kind.
    [Theory]
    [InlineData("xunit 2 through VSTest", "", "", "", "", "xunit", false, TestRunSetupRunner.VSTest)]
    [InlineData("MSTest through VSTest", "false", "", "false", "", "MSTest.TestAdapter", false, TestRunSetupRunner.VSTest)]
    [InlineData("MSTest runner", "true", "", "true", "", "MSTest", false, TestRunSetupRunner.TestingPlatform)]
    [InlineData("NUnit runner", "", "", "", "true", "NUnit3TestAdapter", false, TestRunSetupRunner.TestingPlatform)]
    [InlineData("xUnit.net v3 on the platform", "true", "true", "", "", "xunit.v3", false, TestRunSetupRunner.TestingPlatform)]
    [InlineData("xUnit.net v3 on its own runner", "true", "", "", "", "xunit.v3", false, TestRunSetupRunner.Unsupported)]
    [InlineData("xUnit.net v3 3.x through VSTest", "", "", "", "", "xunit.v3", false, TestRunSetupRunner.VSTest)]
    [InlineData("anything under a global.json that asks for the platform", "", "", "", "", "MSTest", true, TestRunSetupRunner.TestingPlatform)]
    [InlineData("a project that says it is no platform application", "false", "", "", "", "xunit", true, TestRunSetupRunner.VSTest)]
    public void HowAProjectRunsFollowsItsEvaluatedProperties(string kind, string application, string useRunner, string msTestRunner, string nUnitRunner, string package, bool globalJson,
        TestRunSetupRunner expected)
    {
        var (runner, reason) = TestRunSetupProject.Detect(Properties(("IsTestingPlatformApplication", application), ("UseMicrosoftTestingPlatformRunner", useRunner),
            ("EnableMSTestRunner", msTestRunner), ("EnableNUnitRunner", nUnitRunner)), [package], globalJson);
        Assert.True(expected == runner, kind);
        Assert.Equal(expected == TestRunSetupRunner.Unsupported, reason is not null);
    }

    [Fact]
    public void TestingPlatformDotnetTestSupportAloneMakesAPlatformProject() =>
        Assert.Equal(TestRunSetupRunner.TestingPlatform, TestRunSetupProject.Detect(Properties(("TestingPlatformDotnetTestSupport", "True")), [], false).Runner);

    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><EnableMSTestRunner>true</EnableMSTestRunner></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"MSTest.Sdk/4.0.2\"></Project>", true)]
    [InlineData("<ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"4.0.4\" /></ItemGroup>", true)]
    [InlineData("<ItemGroup><PackageReference Include=\"MSTest\" Version=\"4.5.3\" /></ItemGroup>", true)]
    [InlineData("<PropertyGroup><TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport></PropertyGroup>", true)]
    [InlineData("<PropertyGroup><EnableNUnitRunner>true</EnableNUnitRunner></PropertyGroup>", true)]
    [InlineData("<ItemGroup><PackageReference Include=\"xunit\" Version=\"2.9.3\" /><PackageReference Include=\"xunit.runner.visualstudio\" Version=\"3.1.4\" /></ItemGroup>", false)]
    [InlineData("<ItemGroup><PackageReference Include=\"MSTest.TestFramework\" Version=\"4.5.3\" /></ItemGroup>", false)]
    public void AProjectFileThatCouldUseThePlatformIsEvaluated(string text, bool expected) => Assert.Equal(expected, TestRunSetupProject.HasPlatformHints(text));

    [Theory]
    [InlineData("{ \"test\": { \"runner\": \"Microsoft.Testing.Platform\" } }", true)]
    [InlineData("{ \"sdk\": { \"version\": \"10.0.100\" }, // comment\n \"test\": { \"runner\": \"microsoft.testing.platform\" }, }", true)]
    [InlineData("{ \"test\": { \"runner\": \"VSTest\" } }", false)]
    [InlineData("{ \"sdk\": { \"version\": \"10.0.100\" } }", false)]
    [InlineData("{ \"test\": \"Microsoft.Testing.Platform\" }", false)]
    [InlineData("not json", false)]
    public void AGlobalJsonAsksForThePlatformInItsTestRunner(string json, bool expected) => Assert.Equal(expected, TestRunSetupProject.AsksForTestingPlatform(json));

    [Theory]
    [InlineData("net10.0", "", "net10.0")]
    [InlineData("", "net8.0;net10.0;", "net8.0|net10.0")]
    [InlineData("net10.0", "net8.0; net48", "net8.0|net48")]
    [InlineData("", "", "")]
    public void TheFrameworksAreThoseTheProjectLists(string single, string many, string expected) =>
        Assert.Equal(expected, string.Join('|', TestRunSetupProject.FrameworksOf(Properties(("TargetFramework", single), ("TargetFrameworks", many)))));

    [Fact]
    public void WhatMSBuildPrintsIsReadIntoPropertiesAndPackages()
    {
        var (properties, packages) = TestRunSetupProject.ReadEvaluation("""
            {
              "Properties": { "TargetFramework": "net10.0", "IsTestingPlatformApplication": "true", "RunSettingsFilePath": "" },
              "Items": { "PackageReference": [ { "Identity": "xunit.v3", "Version": "4.0.4" }, { "Identity": "Microsoft.NET.Test.Sdk" } ] }
            }
            """);
        Assert.Equal(("net10.0", "true", ""), (properties["TargetFramework"], properties["isTestingPlatformApplication"], properties["RunSettingsFilePath"]));
        Assert.Equal(["xunit.v3", "Microsoft.NET.Test.Sdk"], packages);
        Assert.Throws<InvalidOperationException>(() => TestRunSetupProject.ReadEvaluation("MSBuild version 18"));
    }

    [Fact]
    public async Task TheNearestGlobalJsonDecidesAndAProjectIsAskedAgainOnlyWhenItsFilesChange()
    {
        var project = Path.Combine(_root, "src", "Shop.Tests", "Shop.Tests.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        await File.WriteAllTextAsync(Path.Combine(_root, "global.json"), "{ \"test\": { \"runner\": \"Microsoft.Testing.Platform\" } }");
        Assert.Equal(Path.Combine(_root, "global.json"), TestRunSetupProject.FindGlobalJson(project));
        await File.WriteAllTextAsync(Path.Combine(_root, "src", "global.json"), "{ }");
        Assert.Equal(Path.Combine(_root, "src", "global.json"), TestRunSetupProject.FindGlobalJson(project));
        await File.WriteAllTextAsync(Path.Combine(_root, "Directory.Build.props"), "<Project />");
        Assert.Equal([project, Path.Combine(_root, "Directory.Build.props")], TestRunSetupProject.ImportedFiles(project));

        // Nothing in these files can switch the platform on, so MSBuild is not asked and the answer is kept.
        var build = new BuildService();
        var first = await build.InspectTestProjectAsync(project, "Debug", evaluate: false);
        Assert.Equal((TestRunSetupRunner.VSTest, false), (first.Runner, first.IsEvaluated));
        Assert.Same(first, await build.InspectTestProjectAsync(project, "Debug", evaluate: false));
        Assert.Equal(TestRunSetupRunner.VSTest, (await build.InspectTestProjectAsync(Path.Combine(_root, "Shop.sln"), "Debug", evaluate: true)).Runner);
    }

    // ------------------------------------------------------------------ Settings files

    [Fact]
    public void SettingsFilesAreFoundOutsideBuildOutputPackagesAndVersionControl()
    {
        foreach (var path in new[] { "ci.runsettings", "tests/Shop.Tests/local.RunSettings", "tests/Shop.Tests/bin/Debug/copied.runsettings", "tests/obj/x.runsettings",
            ".git/y.runsettings", "web/node_modules/z.runsettings", "notes.runsettings.txt" })
        {
            var full = Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "<RunSettings />");
        }
        var found = TestRunSetupFiles.FindRunSettings(_root).Select(path => Path.GetRelativePath(_root, path).Replace('\\', '/')).ToArray();
        Assert.Equal(["ci.runsettings", "tests/Shop.Tests/local.RunSettings"], found);
        Assert.Empty(TestRunSetupFiles.FindRunSettings(Path.Combine(_root, "missing")));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => TestRunSetupFiles.FindRunSettings(_root, cancelled.Token));
    }

    // ------------------------------------------------------------------ Keeping a setup

    // Stands in for Windows data protection: what it writes is plainly not what was typed.
    private static string Protect(string value) => "p:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(new string(value.Reverse().ToArray())));

    private static string Unprotect(string value) => value.StartsWith("p:", StringComparison.Ordinal)
        ? new string(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(value[2..])).Reverse().ToArray()) : throw new System.Security.Cryptography.CryptographicException("Another user's.");

    private static string Value() => string.Concat("probe", "-value-", "4711");

    [Fact]
    public async Task ASetupIsKeptPerWorkspaceWithItsValuesProtected()
    {
        var store = new TestRunSetupStore(_root, Protect, Unprotect);
        var workspace = Path.Combine(_root, "Shop.sln");
        Assert.Equal(TestRunSetup.None, (await store.LoadAsync(workspace)).Setup);

        var setup = new TestRunSetup(Path.Combine(_root, "ci.runsettings"), [new("SHOP_PROBE", Value()), new("EMPTY", "")], "Release", "net8.0", "--blame");
        await store.SaveAsync(workspace, setup);
        var (loaded, unreadable) = await new TestRunSetupStore(_root, Protect, Unprotect).LoadAsync(workspace);
        Assert.Equal((setup.SettingsFile, setup.Configuration, setup.Framework, setup.ExtraArguments), (loaded.SettingsFile, loaded.Configuration, loaded.Framework, loaded.ExtraArguments));
        Assert.Equal(setup.Variables, loaded.Variables);
        Assert.Empty(unreadable);
        // Outside the repository, and no value as it was typed.
        var file = Assert.Single(Directory.GetFiles(Path.Combine(_root, "test-run-setup")));
        Assert.DoesNotContain(Value(), await File.ReadAllTextAsync(file), StringComparison.Ordinal);
        Assert.Contains("SHOP_PROBE", await File.ReadAllTextAsync(file), StringComparison.Ordinal);
        Assert.Equal(TestRunSetup.None, (await store.LoadAsync(Path.Combine(_root, "Other.sln"))).Setup);
    }

    [Fact]
    public async Task AValueThatCannotBeReadBackIsEmptyAndNamed()
    {
        var workspace = Path.Combine(_root, "Shop.sln");
        await new TestRunSetupStore(_root, value => "other:" + value, Unprotect).SaveAsync(workspace, new(Environment: [new("SHOP_PROBE", Value())]));
        var (loaded, unreadable) = await new TestRunSetupStore(_root, Protect, Unprotect).LoadAsync(workspace);
        Assert.Equal([new TestRunSetupVariable("SHOP_PROBE", "")], loaded.Variables);
        Assert.Equal(["SHOP_PROBE"], unreadable);
    }
}
