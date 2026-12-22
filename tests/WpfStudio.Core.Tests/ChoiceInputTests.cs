using WpfStudio.Core.ChoiceInputs;

namespace WpfStudio.Core.Tests;

/// <summary>The second pass of pickers and checks: the rules each converted box applies while it is typed.</summary>
public sealed class ChoiceInputTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-choice-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    // ------------------------------------------------------------------ Environment variables

    [Fact]
    public void WellKnownVariablesAreListedOnceWithWhatTheyDo()
    {
        var names = ChoiceInputEnvironment.WellKnown.Select(variable => variable.Name).ToArray();
        Assert.Contains("DOTNET_ENVIRONMENT", names);
        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(ChoiceInputEnvironment.WellKnown, variable => Assert.False(string.IsNullOrWhiteSpace(variable.Description)));
        Assert.All(names, name => Assert.Null(ChoiceInputEnvironment.Problem(name, "1")));
        // The dropdown shows and matches the name.
        Assert.Equal("DOTNET_ENVIRONMENT", ChoiceInputEnvironment.WellKnown[0].ToString());
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("  ", "")]
    [InlineData("LEVEL", "")]
    [InlineData("My Variable", "x")]
    [InlineData(" PADDED ", "x")]
    public void NamesARunningProgramCanReadAreFine(string name, string value) => Assert.Null(ChoiceInputEnvironment.Problem(name, value));

    [Theory]
    [InlineData("", "Development", "no variable name")]
    [InlineData("A=B", "", "cannot be a variable name")]
    [InlineData("A\tB", "x", "control character")]
    public void NamesThatWouldBeDroppedOrRefusedAreNamed(string name, string value, string expected) =>
        Assert.Contains(expected, ChoiceInputEnvironment.Problem(name, value), StringComparison.Ordinal);

    // ------------------------------------------------------------------ Paths

    [Fact]
    public void APathIsReadFromTheBaseFolderUnlessItHoldsAVariable()
    {
        Assert.Equal(Path.Combine(_folder, "bin", "app.exe"), ChoiceInputPaths.Resolve(Path.Combine("bin", "app.exe"), _folder));
        var full = Path.Combine(_folder, "tool.exe");
        Assert.Equal(full, ChoiceInputPaths.Resolve(full, Path.GetTempPath()));
        Assert.Equal(full, ChoiceInputPaths.Resolve($"  \"{full}\" ", Path.GetTempPath()));
        Assert.Null(ChoiceInputPaths.Resolve("", _folder));
        Assert.Null(ChoiceInputPaths.Resolve("$(OutDir)app.exe", _folder));
        Assert.Null(ChoiceInputPaths.Resolve("%ProgramFiles%\\x.exe", _folder));
        Assert.True(ChoiceInputPaths.HasVariable("%USERPROFILE%\\x"));
        Assert.False(ChoiceInputPaths.HasVariable("100% done"));
    }

    [Fact]
    public void AProgramPathIsMarkedWhenNothingOrAFolderIsThere()
    {
        var program = Path.Combine(_folder, "host.exe");
        File.WriteAllText(program, "");
        Directory.CreateDirectory(Path.Combine(_folder, "bin"));
        Assert.Null(Note("host.exe", ChoiceInputPathKind.File));
        Assert.Null(Note(program, ChoiceInputPathKind.File));
        Assert.Contains("no file at this path", Note("missing.exe", ChoiceInputPathKind.File), StringComparison.Ordinal);
        Assert.Contains("This is a folder", Note("bin", ChoiceInputPathKind.File), StringComparison.Ordinal);
        // Nothing typed and variables are not marked; characters Windows refuses are.
        Assert.Null(Note("", ChoiceInputPathKind.File));
        Assert.Null(Note("$(TargetDir)host.exe", ChoiceInputPathKind.File));
        Assert.Contains("“|”", Note("a|b.exe", ChoiceInputPathKind.File), StringComparison.Ordinal);
        Assert.Contains("“*”", Note("*.exe", ChoiceInputPathKind.File), StringComparison.Ordinal);
    }

    [Fact]
    public void AWorkingFolderIsMarkedWhenItIsMissingOrAFile()
    {
        File.WriteAllText(Path.Combine(_folder, "file.txt"), "");
        Directory.CreateDirectory(Path.Combine(_folder, "work"));
        Assert.Null(Note("work", ChoiceInputPathKind.Folder));
        Assert.Null(Note(".", ChoiceInputPathKind.Folder));
        Assert.Contains("no folder at this path", Note("gone", ChoiceInputPathKind.Folder), StringComparison.Ordinal);
        Assert.Contains("This is a file", Note("file.txt", ChoiceInputPathKind.Folder), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\Tools\host.exe", null)]
    [InlineData(@"\\?\C:\Tools\host.exe", null)]
    [InlineData(@"C:\a:b", "“:”")]
    [InlineData("a<b", "“<”")]
    [InlineData("a\u0001b", "control character")]
    public void WindowsPathCharactersAreCheckedTheSameOnEveryMachine(string path, string? expected)
    {
        var bad = ChoiceInputPaths.InvalidCharacter(path);
        if (expected is null) Assert.Null(bad);
        else Assert.Contains(expected, bad, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePathIsLookedAtOffTheCallingThread()
    {
        File.WriteAllText(Path.Combine(_folder, "here.exe"), "");
        Assert.Null(await ChoiceInputPaths.NoteAsync("here.exe", _folder, ChoiceInputPathKind.File, CancellationToken.None));
        Assert.NotNull(await ChoiceInputPaths.NoteAsync("there.exe", _folder, ChoiceInputPathKind.File, CancellationToken.None));
    }

    private string? Note(string text, ChoiceInputPathKind kind) => ChoiceInputPaths.Note(text, _folder, kind, File.Exists, Directory.Exists);

    // ------------------------------------------------------------------ Latest check only

    [Fact]
    public async Task OnlyTheLatestCheckIsApplied()
    {
        var latest = new ChoiceInputLatest { Pause = TimeSpan.Zero };
        var applied = new List<string>();
        var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var older = latest.RunAsync(_ => first.Task, applied.Add);
        var newer = latest.RunAsync(_ => Task.FromResult("new"), applied.Add);
        await newer;
        first.SetResult("old");
        await older;
        Assert.Equal(["new"], applied);

        var cancelled = latest.RunAsync(token => Task.Delay(Timeout.Infinite, token).ContinueWith(_ => "never", TaskScheduler.Default), applied.Add);
        latest.Cancel();
        await cancelled;
        Assert.Equal(["new"], applied);
    }

    [Fact]
    public async Task ACheckWaitsForTypingToPause()
    {
        var latest = new ChoiceInputLatest { Pause = TimeSpan.FromSeconds(30) };
        var started = 0;
        var waiting = latest.RunAsync(_ =>
        {
            started++;
            return Task.FromResult(1);
        }, _ => { });
        latest.Cancel();
        await waiting;
        Assert.Equal(0, started);
    }

    // ------------------------------------------------------------------ Packages

    [Theory]
    [InlineData("")]
    [InlineData("Newtonsoft.Json")]
    [InlineData("CommunityToolkit.Mvvm")]
    [InlineData("my_pkg-2")]
    [InlineData("7zip")]
    public void PackageIdsTheCommandTakesHaveNoProblem(string id) => Assert.Null(ChoiceInputPackages.IdProblem(id));

    [Theory]
    [InlineData("Newtonsoft Json", "no spaces")]
    [InlineData(".Hidden", "starts with a letter or a digit")]
    [InlineData("Pkg/Name", "“/”")]
    [InlineData("Pkg@1.0", "“@”")]
    public void PackageIdsTheCommandRefusesSayWhy(string id, string expected) =>
        Assert.Contains(expected, ChoiceInputPackages.IdProblem(id), StringComparison.Ordinal);

    [Fact]
    public void APackageIdHasAtMostOneHundredCharacters()
    {
        Assert.Null(ChoiceInputPackages.IdProblem(new string('a', 100)));
        Assert.Contains("100", ChoiceInputPackages.IdProblem(new string('a', 101)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("8.4.2")]
    [InlineData("1.0")]
    [InlineData("1.2.3.4")]
    [InlineData("9.0.0-preview.1")]
    [InlineData("1.0.0+build.5")]
    [InlineData(" 8.0.1 ")]
    public void ExactVersionsCanBeInstalled(string version) => Assert.Null(ChoiceInputPackages.VersionProblem(version));

    [Theory]
    [InlineData("1.*", "floating")]
    [InlineData("[1.0,2.0)", "range")]
    [InlineData("(,2.0]", "range")]
    [InlineData("$(MyVersion)", "MSBuild property")]
    [InlineData("8", "8.0")]
    [InlineData("latest", "is not a version")]
    [InlineData("1.2.3.4.5", "is not a version")]
    public void OtherVersionTextSaysWhatToDoInstead(string version, string expected) =>
        Assert.Contains(expected, ChoiceInputPackages.VersionProblem(version), StringComparison.Ordinal);

    [Fact]
    public void AVersionTheFeedDoesNotListIsAWarning()
    {
        Assert.Null(ChoiceInputPackages.UnlistedNote("1.0.0", []));
        Assert.Null(ChoiceInputPackages.UnlistedNote("1.0.0", ["2.0.0", "1.0.0"]));
        // NuGet treats 1.0 and 1.0.0 as the same version.
        Assert.Null(ChoiceInputPackages.UnlistedNote("1.0", ["1.0.0"]));
        Assert.Null(ChoiceInputPackages.UnlistedNote("1.*", ["1.0.0"]));
        Assert.Contains("does not list 3.0.0", ChoiceInputPackages.UnlistedNote("3.0.0", ["1.0.0"]), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ DevOps

    [Theory]
    [InlineData("", new int[0])]
    [InlineData("12, 34", new[] { 12, 34 })]
    [InlineData("#7 AB#9;7", new[] { 7, 9 })]
    public void WorkItemListsAreReadAsNumbers(string text, int[] expected)
    {
        var (numbers, problem) = ChoiceInputDevOps.WorkItems(text);
        Assert.Null(problem);
        Assert.Equal(expected, numbers);
    }

    [Theory]
    [InlineData("7, x", "“x” is not a work item number")]
    [InlineData("0", "“0”")]
    [InlineData("-3", "“-3”")]
    [InlineData("99999999999", "“99999999999”")]
    public void AWorkItemThatIsNotANumberIsNamed(string text, string expected) =>
        Assert.Contains(expected, ChoiceInputDevOps.WorkItems(text).Problem, StringComparison.Ordinal);

    [Fact]
    public void ATargetBranchMustBeOneTheRemoteHasAndNotTheSource()
    {
        string[] remote = ["develop", "main"];
        Assert.Null(ChoiceInputDevOps.TargetBranchProblem("main", remote, "feature/x"));
        Assert.Null(ChoiceInputDevOps.TargetBranchProblem("", remote, "feature/x"));
        Assert.Contains("into itself", ChoiceInputDevOps.TargetBranchProblem("feature/x", remote, "feature/x"), StringComparison.Ordinal);
        Assert.Contains("no branch mian", ChoiceInputDevOps.TargetBranchProblem("mian", remote, "feature/x"), StringComparison.Ordinal);
        Assert.Contains("has main; branch names are case-sensitive", ChoiceInputDevOps.TargetBranchProblem("Main", remote, "feature/x"), StringComparison.Ordinal);
        // Without the remote's list, or with one that may have been cut short, only the service can say.
        Assert.Null(ChoiceInputDevOps.TargetBranchProblem("anything", [], "feature/x"));
        var longList = Enumerable.Range(0, ChoiceInputDevOps.BranchListLimit).Select(i => $"b{i}").ToArray();
        Assert.Null(ChoiceInputDevOps.TargetBranchProblem("anything", longList, "feature/x"));
    }

    [Theory]
    [InlineData("feature/{id}-{title}", null)]
    [InlineData("users/ada/{ID}", null)]
    [InlineData("feature/{title}", "must contain {id}")]
    [InlineData("", "Choose a template")]
    public void ABranchTemplateMustNameTheWorkItem(string template, string? expected)
    {
        var problem = ChoiceInputDevOps.BranchTemplateProblem(template);
        if (expected is null) Assert.Null(problem);
        else Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("feature/{id}-{title}", null)]
    [InlineData("{type}/{id}", null)]
    [InlineData("feature/{id}-{name}", "{name} is not replaced")]
    [InlineData("feature/{id}-{title", "without its pair")]
    [InlineData("feature/{id}}", "without its pair")]
    public void BracesThatAreNotPlaceholdersAreAWarning(string template, string? expected)
    {
        var note = ChoiceInputDevOps.BranchTemplateNote(template);
        if (expected is null) Assert.Null(note);
        else Assert.Contains(expected, note, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryOfferedTemplateCanBeSavedWithoutAWarning() => Assert.All(ChoiceInputDevOps.BranchTemplates, template =>
    {
        Assert.Null(ChoiceInputDevOps.BranchTemplateProblem(template));
        Assert.Null(ChoiceInputDevOps.BranchTemplateNote(template));
    });

    [Theory]
    [InlineData("main", null)]
    [InlineData("release/1", null)]
    [InlineData("refs/tags/v1.0", null)]
    [InlineData("", "Choose the branch")]
    [InlineData("my branch", "spaces")]
    [InlineData("a..b", "..")]
    [InlineData("feature/", "start or end")]
    public void APipelineRunsOnANameGitWouldTake(string branch, string? expected)
    {
        var problem = ChoiceInputDevOps.RunBranchProblem(branch);
        if (expected is null) Assert.Null(problem);
        else Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void ARunBranchTheRemoteDoesNotListIsOnlyAWarning()
    {
        string[] remote = ["main", "release/1"];
        Assert.Null(ChoiceInputDevOps.RunBranchNote("main", remote));
        Assert.Null(ChoiceInputDevOps.RunBranchNote("refs/tags/v1", remote));
        Assert.Null(ChoiceInputDevOps.RunBranchNote("v1", []));
        Assert.Contains("no branch v1", ChoiceInputDevOps.RunBranchNote("v1", remote), StringComparison.Ordinal);
        Assert.Contains("has main", ChoiceInputDevOps.RunBranchNote("MAIN", remote), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ XAML

    [Theory]
    [InlineData("")]
    [InlineData("Border")]
    [InlineData("local:Card")]
    [InlineData("  StackPanel ")]
    [InlineData("ui:Expander_2")]
    public void ElementNamesAreFine(string name) => Assert.Null(ChoiceInputXaml.ContainerProblem(name));

    [Theory]
    [InlineData("<Border>", "without < and >, such as Border")]
    [InlineData("<Border/>", "without < and >")]
    [InlineData("Border Margin=\"4\"", "only the element's name")]
    [InlineData("a:b:c", "one prefix")]
    [InlineData("1x:Card", "is not a namespace prefix")]
    [InlineData("Grid.Row", "names a property")]
    [InlineData("9Border", "is not an element name")]
    [InlineData("Bor$der", "is not an element name")]
    public void TextThatIsNotAnElementNameSaysWhy(string name, string expected) =>
        Assert.Contains(expected, ChoiceInputXaml.ContainerProblem(name), StringComparison.Ordinal);

    // ------------------------------------------------------------------ Runtime DAC

    [Fact]
    public void ADacMustBeAFileAtAFullPath()
    {
        var dac = Path.Combine(_folder, "mscordaccore.dll");
        File.WriteAllText(dac, "");
        Assert.Null(Dac(""));
        Assert.Null(Dac(dac));
        Assert.Contains("full path", Dac("mscordaccore.dll"), StringComparison.Ordinal);
        Assert.Contains("no file at this path", Dac(Path.Combine(_folder, "mscordacwks.dll")), StringComparison.Ordinal);
        Assert.Contains("This is a folder", Dac(_folder), StringComparison.Ordinal);
        // The profiler gets the text as typed, so quotes are a mistake to point out.
        Assert.Contains("“\"”", Dac($"\"{dac}\""), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(@"C:\dumps\mscordaccore.dll", null)]
    [InlineData(@"C:\dumps\mscordaccore_amd64_amd64_8.0.11.dll", null)]
    [InlineData("/dumps/MSCORDACWKS.DLL", null)]
    [InlineData(@"C:\dumps\coreclr.dll", "named mscordaccore")]
    public void AFileNotNamedLikeADacIsAWarning(string path, string? expected)
    {
        var note = ChoiceInputRuntime.DacNameNote(path);
        if (expected is null) Assert.Null(note);
        else Assert.Contains(expected, note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("MyCompany-MyApp", null)]
    [InlineData("MyCompany-MyApp, Microsoft-Extensions-Logging:4:4", null)]
    [InlineData("Microsoft-Extensions-Logging:0x4:4", null)]
    [InlineData("X::Warning", null)]
    [InlineData("X:0xF:5:key=v", null)]
    [InlineData("X:0x1:+1", null)]
    [InlineData(":0x1", "has no provider name")]
    [InlineData("a=1", "is not a provider name")]
    [InlineData("X:zz", "is not a keyword mask")]
    [InlineData("X:0x1:6", "is not a level")]
    [InlineData("X:0x1:-1", "is not a level")]
    [InlineData("X:0x1:Loud", "is not a level")]
    [InlineData("Good, X:1:4:novalue", "is not key=value")]
    public void ExtraProvidersAreCheckedByTheRecordersRules(string text, string? expected)
    {
        var problem = ChoiceInputProviders.Problem(text);
        if (expected is null) Assert.Null(problem);
        else Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    private static string? Dac(string text) => ChoiceInputRuntime.DacProblem(text, File.Exists, Directory.Exists);
}
