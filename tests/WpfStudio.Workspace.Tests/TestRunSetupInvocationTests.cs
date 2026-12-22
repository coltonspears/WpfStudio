using System.Diagnostics;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

/// <summary>The command a test run starts, for each part of a run setup and each kind of project, without running dotnet.</summary>
public sealed class TestRunSetupInvocationTests
{
    private static readonly string ProjectPath = Path.Combine(Path.GetTempPath(), "My shop", "Shop.Tests.csproj");
    private static readonly string SettingsPath = Path.Combine(Path.GetTempPath(), "My shop", "ci.runsettings");
    private static readonly TestRunSetupProject TwoFrameworks = new(ProjectPath, TestRunSetupRunner.VSTest, ["net8.0", "net10.0"]);

    // A value a test sets in the environment. Built from parts so that it is plainly not a real credential.
    private static string SecretValue() => string.Concat("probe", "-value-", "4711");

    private static string[] Arguments(TestRunSetup? setup, string? filter = null, TestRunSetupProject? project = null, string? path = null) =>
        [.. BuildService.CreateTestArguments(new(path ?? ProjectPath, "Release", filter, Setup: setup), "results", project ?? TwoFrameworks)];

    private static int IndexOf(string[] arguments, string value) => Array.IndexOf(arguments, value);

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, true, true)]
    public void EachPartOfTheSetupAddsItsOwnArgumentsToDotnetTest(bool settings, bool framework, bool extra, bool filter)
    {
        var setup = new TestRunSetup(settings ? SettingsPath : null, [new("SHOP_PROBE", SecretValue())], Framework: framework ? "net8.0" : null, ExtraArguments: extra ? "--blame-hang --blame-hang-timeout 5m" : null);
        var arguments = Arguments(setup, filter ? "FullyQualifiedName=Shop.Cart.Adds" : null);

        Assert.Equal(["test", ProjectPath, "--no-build", "--nologo", "--configuration", "Release"], arguments[..6]);
        Assert.Equal(settings, IndexOf(arguments, "--settings") is int s and >= 0 && arguments[s + 1] == SettingsPath);
        Assert.Equal(framework, IndexOf(arguments, "--framework") is int f and >= 0 && arguments[f + 1] == "net8.0");
        Assert.Equal(filter, IndexOf(arguments, "--filter") is int g and >= 0 && arguments[g + 1] == "FullyQualifiedName=Shop.Cart.Adds");
        if (extra) Assert.Equal(["--blame-hang", "--blame-hang-timeout", "5m"], arguments[^3..]);
        else Assert.DoesNotContain("--blame-hang", arguments);
        // The variables go to the process's environment, never to its command line.
        Assert.DoesNotContain(arguments, argument => argument.Contains(SecretValue(), StringComparison.Ordinal) || argument.Contains("SHOP_PROBE", StringComparison.Ordinal));
        Assert.Contains("-m:1", arguments);
    }

    [Fact]
    public void TheSettingsFileComesBeforeTheResultsAndTheFilterLast()
    {
        var arguments = Arguments(new(SettingsPath), "Name=a");
        Assert.True(IndexOf(arguments, "--settings") < IndexOf(arguments, "--results-directory"));
        Assert.Equal(["--filter", "Name=a"], arguments[^2..]);
    }

    [Fact]
    public void AFrameworkTheProjectDoesNotTargetIsLeftOut() => Assert.DoesNotContain("--framework", Arguments(new(Framework: "net9.0")));

    [Fact]
    public void AFrameworkIsPassedWhenTheProjectsFrameworksAreNotKnown() =>
        Assert.Contains("--framework", Arguments(new(Framework: "net9.0"), project: new(ProjectPath, TestRunSetupRunner.VSTest, [], IsEvaluated: false)));

    [Fact]
    public void AFrameworkIsNotPassedForAWholeSolution() =>
        Assert.DoesNotContain("--framework", Arguments(new(Framework: "net8.0"), path: Path.Combine(Path.GetTempPath(), "Shop.sln"), project: new(ProjectPath, TestRunSetupRunner.VSTest, [], IsEvaluated: false)));

    [Fact]
    public void ExtraArgumentsAreSplitAsLaunchProfileArgumentsAre()
    {
        var arguments = Arguments(new(ExtraArguments: "--blame \"--results-directory x\" -- RunConfiguration.TreatNoTestsAsError=true"));
        Assert.Equal(["--blame", "--results-directory x", "--", "RunConfiguration.TreatNoTestsAsError=true"], arguments[^4..]);
        Assert.Equal(["a b", "c\"d"], new TestRunSetup(ExtraArguments: "\"a b\" c\\\"d").ExtraArgumentList);
        Assert.Empty(new TestRunSetup(ExtraArguments: "   ").ExtraArgumentList);
    }

    [Fact]
    public void AFilterIsWrittenInMSBuildsEscapesForDotnetTest()
    {
        var arguments = Arguments(null, "DisplayName=Shop.Cart.Odd\\(s: \"a,b;c%\"\\)");
        Assert.Equal("DisplayName=Shop.Cart.Odd\\(s: %22a%2Cb%3Bc%25%22\\)", arguments[^1]);
    }

    [Theory]
    [InlineData("--report-trx", false, false)]
    [InlineData("--report-trx", true, false)]
    [InlineData("--report-trx", false, true)]
    [InlineData("--report-trx", true, true)]
    [InlineData("--report-xunit-trx", false, false)]
    [InlineData("--report-xunit-trx", true, false)]
    [InlineData("--report-xunit-trx", false, true)]
    [InlineData("--report-xunit-trx", true, true)]
    public void ATestingPlatformApplicationGetsThatPlatformsArguments(string report, bool settings, bool filter)
    {
        var request = new TestRunRequest(ProjectPath, "Debug", filter ? "DisplayName=Shop.Cart.Odd\\(s: \"a,b\"\\)" : null,
            Setup: new(settings ? SettingsPath : null, [new("SHOP_PROBE", SecretValue())], ExtraArguments: "--timeout 2m"));
        string[] arguments = [.. BuildService.CreateTestingPlatformArguments(request, report, "results")];

        Assert.Equal(["--results-directory", "results", report, "--ignore-exit-code", "8"], arguments[..5]);
        Assert.Equal(["--timeout", "2m"], arguments[^2..]);
        // xUnit.net v3 does not take a settings file; the others do.
        Assert.Equal(settings && report == "--report-trx", arguments.Contains("--settings"));
        // No MSBuild stands between, so the filter goes as it is.
        Assert.Equal(filter, arguments.Contains("DisplayName=Shop.Cart.Odd\\(s: \"a,b\"\\)"));
        Assert.DoesNotContain(arguments, argument => argument.Contains(SecretValue(), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("--report-trx", false, true)]
    [InlineData("--report-trx", true, true)]
    [InlineData("--report-xunit-trx", false, false)]
    [InlineData("--report-xunit-trx", true, false)]
    public void ATestingPlatformApplicationGetsTheProjectsOwnSettingsFileUnlessTheSetupChoosesAnother(string report, bool chosen, bool passed)
    {
        var own = Path.Combine(Path.GetTempPath(), "My shop", "project.runsettings");
        var project = new TestRunSetupProject(ProjectPath, TestRunSetupRunner.TestingPlatform, ["net10.0"], own);
        var request = new TestRunRequest(ProjectPath, "Debug", Setup: new(chosen ? SettingsPath : null));
        string[] arguments = [.. BuildService.CreateTestingPlatformArguments(request, report, "results", project)];

        var index = Array.IndexOf(arguments, "--settings");
        Assert.Equal(passed, index >= 0);
        if (passed) Assert.Equal(chosen ? SettingsPath : own, arguments[index + 1]);
    }

    [Theory]
    [InlineData("--report-trx", "Microsoft.Testing.Platform.dll", "Microsoft.Testing.Extensions.TrxReport.dll", "MSTest.TestFramework.dll")]
    [InlineData("--report-xunit-trx", "Microsoft.Testing.Platform.dll", "xunit.v3.core.dll", "xunit.v3.mtp-v2.dll")]
    [InlineData("--report-trx", "xunit.v3.core.dll", "Microsoft.Testing.Extensions.TrxReport.dll", "x.dll")]
    [InlineData(null, "Microsoft.Testing.Platform.dll", "NUnit.Framework.dll", "x.dll")]
    public void TheReportOptionFollowsTheExtensionsBuiltBesideTheTests(string? expected, string a, string b, string c) =>
        Assert.Equal(expected, BuildService.TestingPlatformReportOption([Path.Combine("bin", a), Path.Combine("bin", b), Path.Combine("bin", c)]));

    // ------------------------------------------------------------------ A whole run, with the process replaced

    private static async Task<(TestRunResult Result, List<ProcessStartInfo> Starts, List<string> Output)> RunAsync(TestRunRequest request, string? trx = null)
    {
        var starts = new List<ProcessStartInfo>();
        var output = new List<string>();
        using var substitute = BuildService.SubstituteProcesses(async (start, line, cancel) =>
        {
            starts.Add(start);
            line("  Passed Shop.Cart.Adds [1 ms]", false);
            if (trx is not null)
            {
                var directory = start.ArgumentList[start.ArgumentList.IndexOf("--results-directory") + 1];
                Directory.CreateDirectory(directory);
                await File.WriteAllTextAsync(Path.Combine(directory, "results.trx"), trx, cancel);
            }
            return 0;
        });
        var result = await new BuildService().RunTestsAsync(request, step =>
        {
            lock (output) output.Add(step.Text);
        });
        return (result, starts, output);
    }

    private static string TempProject()
    {
        var directory = Directory.CreateTempSubdirectory("WpfStudio-RunSetup-").FullName;
        var path = Path.Combine(directory, "Shop.Tests.csproj");
        File.WriteAllText(path, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        return path;
    }

    [Fact]
    public async Task VariablesReachTheTestProcessAndNeverTheOutput()
    {
        var project = TempProject();
        try
        {
            var setup = new TestRunSetup(Environment: [new("SHOP_PROBE", SecretValue()), new("SHOP_OTHER", "plain")], ExtraArguments: "--blame " + SecretValue());
            var (_, starts, output) = await RunAsync(new(project, "Debug", Setup: setup));
            var start = Assert.Single(starts);
            Assert.Equal((SecretValue(), "plain", "en"), (start.Environment["SHOP_PROBE"], start.Environment["SHOP_OTHER"], start.Environment["DOTNET_CLI_UI_LANGUAGE"]));
            var echo = Assert.Single(output, line => line.StartsWith("> dotnet test", StringComparison.Ordinal));
            Assert.Contains("SHOP_PROBE, SHOP_OTHER (values not shown)", echo, StringComparison.Ordinal);
            // Typed into the arguments too, the value is still not shown, though it is passed.
            Assert.DoesNotContain(output, line => line.Contains(SecretValue(), StringComparison.Ordinal));
            Assert.Contains(SecretValue(), start.ArgumentList);
            Assert.Contains("--blame •••", echo, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [Fact]
    public async Task AValueATestPrintsIsHiddenInTheOutputAndAShortOneIsLeft()
    {
        var project = TempProject();
        try
        {
            var output = new List<string>();
            using var substitute = BuildService.SubstituteProcesses((start, line, cancel) =>
            {
                line("  Failed Shop.Cart.Reads [1 ms]", false);
                line("  Expected: on, actual: " + start.Environment["SHOP_PROBE"] + " and " + start.Environment["SHOP_MODE"], false);
                return Task.FromResult(1);
            });
            var setup = new TestRunSetup(Environment: [new("SHOP_PROBE", SecretValue()), new("SHOP_MODE", "plain")]);
            await new BuildService().RunTestsAsync(new(project, "Debug", Setup: setup), step =>
            {
                lock (output) output.Add(step.Text);
            });
            Assert.Contains("  Expected: on, actual: ••• and plain", output);
            Assert.DoesNotContain(output, line => line.Contains(SecretValue(), StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [Fact]
    public async Task ADebugRunAsksEitherPlatformsHostToWait()
    {
        var project = TempProject();
        try
        {
            var (_, starts, _) = await RunAsync(new(project, Debug: true));
            var start = Assert.Single(starts);
            Assert.Equal(("1", "1", "1"), (start.Environment["VSTEST_HOST_DEBUG"], start.Environment["VSTEST_DEBUG_NOBP"], start.Environment["TESTINGPLATFORM_WAIT_ATTACH_DEBUGGER"]));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [Fact]
    public async Task TheResultsFileIsReadIntoCasesThatCanBeRunOneByOne()
    {
        var project = TempProject();
        try
        {
            var (result, starts, _) = await RunAsync(new(project), TestRunSetupSamples.XunitTwo);
            Assert.True(result.HasResults);
            var odd = result.Results.Where(one => one.Method == "Odd").ToArray();
            Assert.Equal(2, odd.Length);
            Assert.All(odd, one => Assert.Equal(TestFramework.XUnit, one.Framework));
            Assert.Equal("FullyQualifiedName=Shop.Cart.Odd&DisplayName=Shop.Cart.Odd\\(s: \"a,b\"\\)", TestFilter.ForCase(odd.Single(one => one.Case == "(s: \"a,b\")"), odd).Filter);
            Assert.Single(starts);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [Fact]
    public async Task ASettingsFileThatIsGoneStopsTheRunWithAWayOut()
    {
        var project = TempProject();
        try
        {
            var gone = Path.Combine(Path.GetDirectoryName(project)!, "gone.runsettings");
            var error = await Assert.ThrowsAsync<FileNotFoundException>(() => RunAsync(new(project, Setup: new(gone))));
            Assert.Contains("Choose another one, or None", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [Fact]
    public async Task AProjectThatCannotRunHereSaysSoAndStartsNothing()
    {
        var project = TempProject();
        try
        {
            var (result, starts, output) = await RunAsync(new(project, Project: new(project, TestRunSetupRunner.Unsupported, [], Reason: TestRunSetupProject.NativeXunitReason)));
            Assert.Empty(starts);
            Assert.False(result.HasResults);
            Assert.Contains(output, line => line.Contains("set UseMicrosoftTestingPlatformRunner to true", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [Fact]
    public async Task AProjectWithoutHintsIsNotEvaluatedAndRunsWithVSTest()
    {
        var project = TempProject();
        try
        {
            var inspected = await new BuildService().InspectTestProjectAsync(project, "Debug", evaluate: false);
            Assert.Equal((TestRunSetupRunner.VSTest, false), (inspected.Runner, inspected.IsEvaluated));
            Assert.Equal("", inspected.Note);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    // ------------------------------------------------------------------ The command as people read it

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("two words", "\"two words\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData(@"C:\My shop\", "\"C:\\My shop\\\\\"")]
    [InlineData("", "\"\"")]
    public void AnArgumentIsQuotedOnlyWhenItNeedsIt(string argument, string expected) => Assert.Equal("dotnet " + expected, TestRunSetupCommand.Render("dotnet", [argument]));

    [Fact]
    public void TheEchoNamesTheVariablesAndHidesEveryValue()
    {
        var start = new ProcessStartInfo("dotnet");
        start.ArgumentList.Add("test");
        start.ArgumentList.Add("--filter");
        start.ArgumentList.Add("Name=" + SecretValue());
        var text = TestRunSetupCommand.Describe(start, new(Environment: [new("A", SecretValue()), new("B", "xy")]));
        Assert.Equal("> dotnet test --filter Name=•••" + Environment.NewLine + "  Environment: A, B (values not shown)", text);
    }

    [Fact]
    public void TheSetupSaysWhatItChangesWithoutValues()
    {
        Assert.False(TestRunSetup.None.IsActive);
        Assert.False(new TestRunSetup(ExtraArguments: "  ").IsActive);
        var setup = new TestRunSetup(SettingsPath, [new("SHOP_PROBE", SecretValue())], "Release", "net8.0", "--blame");
        Assert.True(setup.IsActive);
        Assert.Equal(string.Join(Environment.NewLine, "Settings file: ci.runsettings", "1 environment variable: SHOP_PROBE", "Configuration: Release", "Framework: net8.0", "Extra arguments: --blame"), setup.Describe());
        Assert.DoesNotContain(SecretValue(), setup.Describe(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SHOP_PROBE", null)]
    [InlineData("", "Type a name")]
    [InlineData("  ", "Type a name")]
    [InlineData(" SHOP", "Remove the spaces around the name")]
    [InlineData("A=B", "A name cannot contain =")]
    [InlineData("A\tB", "A name cannot contain a line break or a tab")]
    [InlineData("shop_other", "This name is already set above")]
    public void AVariableNameIsChecked(string name, string? expected) => Assert.Equal(expected, TestRunSetup.CheckName(name, ["SHOP_OTHER"]));
}
