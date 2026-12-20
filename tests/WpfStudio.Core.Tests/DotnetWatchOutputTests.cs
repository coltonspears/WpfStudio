using System.Globalization;
using WpfStudio.Contracts;
using WpfStudio.Core.Run;
using WpfStudio.Workspace;

namespace WpfStudio.Core.Tests;

/// <summary>
/// Run with Hot Reload reads dotnet watch's output. The fixtures are what .NET SDK 10.0.405 printed for a small console program
/// (paths shortened to /work/HrApp, the program's repeated lines cut), with stdout redirected as the IDE runs it.
/// </summary>
public sealed class DotnetWatchOutputTests
{
    // Started with --non-interactive: a supported edit, a rude edit that dotnet watch restarts for, a compile error, its fix.
    private const string NonInteractive = """
        dotnet watch 🔥 Hot reload enabled. For a list of supported edits, see https://aka.ms/dotnet/hot-reload.
        dotnet watch 💡 Press Ctrl+R to restart.
          Determining projects to restore...
          All projects are up-to-date for restore.
          HrApp -> /work/HrApp/bin/Debug/net10.0/HrApp.dll

        Build succeeded.
            0 Warning(s)
            0 Error(s)

        Time Elapsed 00:00:01.78
        dotnet watch ⌚ Loading projects ...
        dotnet watch ⌚ Loaded 1 project(s) in 0.4s.
        tick A
        dotnet watch ⌚ Waiting for changes
        tick A
        dotnet watch ⌚ File updated: ./Program.cs
        tick A
        dotnet watch 🔥 C# and Razor changes applied in 1261ms.
        tick B
        dotnet watch ⌚ File updated: ./Program.cs
        dotnet watch 🔥 Restart is needed to apply the changes.
        dotnet watch ⌚ [HrApp (net10.0)] Exited
          Determining projects to restore...
          All projects are up-to-date for restore.
          HrApp -> /work/HrApp/bin/Debug/net10.0/HrApp.dll

        Build succeeded.
            0 Warning(s)
            0 Error(s)

        Time Elapsed 00:00:01.68
        dotnet watch ⌚ Loading projects ...
        dotnet watch ⌚ Loaded 1 project(s) in 0.2s.
        dotnet watch ⌚ Waiting for changes
        tick C2
        dotnet watch ⌚ File updated: ./Program.cs
        dotnet watch 🔥 Unable to apply changes due to compilation errors.
        dotnet watch ❌ /work/HrApp/Program.cs(7,62): error CS0103: The name 'undefinedName' does not exist in the current context
        tick C2
        dotnet watch ⌚ File updated: ./Program.cs
        dotnet watch 🔥 C# and Razor changes applied in 93ms.
        tick D2
        """;

    // DOTNET_WATCH_SUPPRESS_EMOJIS=1 (as the IDE starts it), Release, a launch profile, and a compile error before the first start.
    private const string PlainSymbolsReleaseBuildError = """
        dotnet watch : Hot reload enabled. For a list of supported edits, see https://aka.ms/dotnet/hot-reload.
        dotnet watch : Press Ctrl+R to restart.
          Determining projects to restore...
          All projects are up-to-date for restore.
        /work/HrApp/Program.cs(1,123): error CS0103: The name 'missing' does not exist in the current context [/work/HrApp/HrApp.csproj]

        Build FAILED.

        /work/HrApp/Program.cs(1,123): error CS0103: The name 'missing' does not exist in the current context [/work/HrApp/HrApp.csproj]
            0 Warning(s)
            1 Error(s)

        Time Elapsed 00:00:00.62
        dotnet watch : Loading projects ...
        dotnet watch : Loaded 1 project(s) in 0.4s.
        dotnet watch : Fix the error to continue or press Ctrl+C to exit.
          Determining projects to restore...
          All projects are up-to-date for restore.
          HrApp -> /work/HrApp/bin/Release/net10.0/HrApp.dll

        Build succeeded.
            0 Warning(s)
            0 Error(s)

        Time Elapsed 00:00:02.66
        dotnet watch : Loading projects ...
        dotnet watch : Loaded 1 project(s) in 0.2s.
        dotnet watch : [HrApp (net10.0)] Project does not support Hot Reload: 'Optimize' property is 'True'. Application will be restarted when updated. Set 'Optimize' project property to 'False' to enable Hot Reload.
        dotnet watch : Waiting for changes
        Using launch settings from Properties/launchSettings.json...
        args=hello var=fromprofile
        """;

    // A program that ends by itself, is started again by a save, then gets a change that applies only on restart and one that cannot apply.
    private const string ExitAndRestartWarnings = """
        dotnet watch ⌚ Waiting for changes
        tick A
        dotnet watch ❌ [HrApp (net10.0)] Exited with error code 3
        dotnet watch ⏳ Waiting for a file to change before restarting ...
          Determining projects to restore...
        dotnet watch ⌚ Waiting for changes
        tick B
        dotnet watch ⌚ File updated: ./Program.cs
        dotnet watch ⚠ [HrApp (net10.0)] /work/HrApp/Program.cs(3,11): warning ENC0118: Changing 'top-level code' might not have any effect until the application is restarted. Press "Ctrl + R" to restart.
        dotnet watch 🔥 C# and Razor changes applied in 1234ms.
        dotnet watch ⚠ [HrApp (net10.0)] Attempted to invoke lambda or local function with an unsupported change made while the application is running: /work/HrApp/Program.cs(7,13): error ENC0053: Changing the parameters of local function requires restarting the application.
        dotnet watch 🔥 [HrApp (net10.0)] Restarting application ...
        dotnet watch ⌚ [HrApp (net10.0)] Exited
        dotnet watch ⌚ Waiting for changes
        """;

    // DOTNET_WATCH_SUPPRESS_EMOJIS=1, a compile error before the first start, a save that still does not compile, then the fix. A build
    // after "Fix the error to continue" is not announced by a "File updated" line.
    private const string StartUpBuildFailsTwiceThenSucceeds = """
        dotnet watch : Hot reload enabled. For a list of supported edits, see https://aka.ms/dotnet/hot-reload.
        dotnet watch : Press Ctrl+R to restart.
          Determining projects to restore...
          All projects are up-to-date for restore.
        /work/HrApp/Program.cs(1,44): error CS0103: The name 'missing' does not exist in the current context [/work/HrApp/HrApp.csproj]

        Build FAILED.

        /work/HrApp/Program.cs(1,44): error CS0103: The name 'missing' does not exist in the current context [/work/HrApp/HrApp.csproj]
            0 Warning(s)
            1 Error(s)

        Time Elapsed 00:00:01.43
        dotnet watch : Loading projects ...
        dotnet watch : Loaded 1 project(s) in 0.4s.
        dotnet watch : Fix the error to continue or press Ctrl+C to exit.
          Determining projects to restore...
          All projects are up-to-date for restore.
        /work/HrApp/Program.cs(1,44): error CS0103: The name 'missing2' does not exist in the current context [/work/HrApp/HrApp.csproj]

        Build FAILED.

        /work/HrApp/Program.cs(1,44): error CS0103: The name 'missing2' does not exist in the current context [/work/HrApp/HrApp.csproj]
            0 Warning(s)
            1 Error(s)

        Time Elapsed 00:00:01.36
        dotnet watch : Loading projects ...
        dotnet watch : Loaded 1 project(s) in 0.2s.
        dotnet watch : Fix the error to continue or press Ctrl+C to exit.
          Determining projects to restore...
          All projects are up-to-date for restore.
          HrApp -> /work/HrApp/bin/Debug/net10.0/HrApp.dll

        Build succeeded.
            0 Warning(s)
            0 Error(s)

        Time Elapsed 00:00:02.39
        dotnet watch : Loading projects ...
        dotnet watch : Loaded 1 project(s) in 0.1s.
        tick A
        dotnet watch : Waiting for changes
        tick A
        """;

    private static readonly DateTimeOffset Start = new(2026, 12, 17, 14, 2, 0, TimeSpan.Zero);

    private static string[] Lines(string text) => text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    private static string Clock(DateTimeOffset time) => time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Feeds the lines one second apart and records the chip after each.</summary>
    private static (HotReloadSession Session, List<string> Chips) Replay(string text)
    {
        var session = new HotReloadSession();
        var chips = new List<string>();
        var now = Start;
        foreach (var line in Lines(text))
        {
            now = now.AddSeconds(1);
            session.Apply(DotnetWatchOutput.Classify(line), now);
            chips.Add(session.Chip);
        }
        return (session, chips);
    }

    [Fact]
    public void EveryMessageOfANonInteractiveRunIsClassified()
    {
        var kinds = Lines(NonInteractive).Select(DotnetWatchOutput.Classify).Where(line => line.Kind != DotnetWatchLineKind.Other).Select(line => line.Kind).ToArray();
        Assert.Equal(
        [
            DotnetWatchLineKind.Started, DotnetWatchLineKind.Watching, DotnetWatchLineKind.ChangeDetected, DotnetWatchLineKind.Applied,
            DotnetWatchLineKind.ChangeDetected, DotnetWatchLineKind.RestartNeeded, DotnetWatchLineKind.Exited, DotnetWatchLineKind.Watching,
            DotnetWatchLineKind.ChangeDetected, DotnetWatchLineKind.BuildError, DotnetWatchLineKind.BuildError, DotnetWatchLineKind.ChangeDetected, DotnetWatchLineKind.Applied,
        ], kinds);
    }

    [Fact]
    public void TheProgramsOwnOutputAndBuildOutputAreNotWatchMessages()
    {
        foreach (var line in new[] { "tick A", "  HrApp -> /work/HrApp/bin/Debug/net10.0/HrApp.dll", "Build succeeded.", "args=hello var=fromprofile", "", "dotnet watched the pot" })
            Assert.Equal(DotnetWatchLineKind.Other, DotnetWatchOutput.Classify(line).Kind);
        Assert.False(DotnetWatchOutput.Classify("tick A").FromWatcher);
        Assert.False(DotnetWatchOutput.Classify("dotnet watched the pot").FromWatcher);
        // Messages this version does not know are tolerated, not guessed at.
        var unknown = DotnetWatchOutput.Classify("dotnet watch ⌚ Something new in a later SDK.");
        Assert.True(unknown.FromWatcher);
        Assert.Equal(DotnetWatchLineKind.Other, unknown.Kind);
        Assert.Equal("Something new in a later SDK.", unknown.Message);
    }

    [Theory]
    [InlineData("dotnet watch 🔥 C# and Razor changes applied in 93ms.")]
    [InlineData("dotnet watch : C# and Razor changes applied in 93ms.")]
    // A redirected console without emoji in its code page: replacement characters, or UTF-8 bytes read as code page 437.
    [InlineData("dotnet watch ?? C# and Razor changes applied in 93ms.")]
    [InlineData("dotnet watch ≡ƒöÑ C# and Razor changes applied in 93ms.")]
    [InlineData("dotnet watch 🔥 C# and Razor changes applied in 93ms.\r")]
    public void TheSymbolBeforeTheMessageDoesNotMatter(string line)
    {
        var classified = DotnetWatchOutput.Classify(line);
        Assert.Equal(DotnetWatchLineKind.Applied, classified.Kind);
        Assert.Equal("C# and Razor changes applied in 93ms.", classified.Message);
    }

    [Fact]
    public void TheProjectAndExitCodeAreReadFromTheirBrackets()
    {
        var exited = DotnetWatchOutput.Classify("dotnet watch ❌ [HrApp (net10.0)] Exited with error code 3");
        Assert.Equal((DotnetWatchLineKind.Exited, "HrApp (net10.0)", 3, "Exited with error code 3"), (exited.Kind, exited.Project, exited.ExitCode, exited.Message));
        var plain = DotnetWatchOutput.Classify("dotnet watch ⌚ [HrApp (net10.0)] Exited");
        Assert.Equal((DotnetWatchLineKind.Exited, (int?)null), (plain.Kind, plain.ExitCode));
    }

    [Theory]
    [InlineData("dotnet watch 🔥 Restart is needed to apply the changes.", DotnetWatchLineKind.RestartNeeded)]
    [InlineData("dotnet watch ❌ [HrApp (net10.0)] /work/HrApp/Program.cs(8,13): error ENC0014: Updating the base class and/or base interface(s) of class requires restarting the application.", DotnetWatchLineKind.RestartNeeded)]
    [InlineData("  ❔ Do you want to restart your app? Yes (y) / No (n) / Always (a) / Never (v)", DotnetWatchLineKind.Other)]
    [InlineData("dotnet watch 🔥 [HrApp (net10.0)] Restarting application ...", DotnetWatchLineKind.Restarting)]
    [InlineData("dotnet watch ⏳ Waiting for a file to change before restarting ...", DotnetWatchLineKind.WaitingAfterExit)]
    [InlineData("dotnet watch : Fix the error to continue or press Ctrl+C to exit.", DotnetWatchLineKind.BuildError)]
    [InlineData("dotnet watch 🔥 Hot reload suspended. To continue hot reload, press \"Ctrl + R\".", DotnetWatchLineKind.RestartSuggested)]
    [InlineData("dotnet watch : [HrApp (net10.0)] Project does not support Hot Reload: 'Optimize' property is 'True'. Application will be restarted when updated. Set 'Optimize' project property to 'False' to enable Hot Reload.", DotnetWatchLineKind.NoHotReload)]
    [InlineData("dotnet watch ⌚ File added: ./Views/NewView.cs", DotnetWatchLineKind.ChangeDetected)]
    [InlineData("dotnet watch 🔥 Static asset changes applied in 12ms.", DotnetWatchLineKind.Applied)]
    [InlineData("dotnet watch : No managed code changes to apply.", DotnetWatchLineKind.Watching)]
    public void MessagesOfEachKind(string line, DotnetWatchLineKind kind) => Assert.Equal(kind, DotnetWatchOutput.Classify(line).Kind);

    [Fact]
    public void ARunWithAnEditARudeEditAndACompileErrorEndsAppliedWithoutABanner()
    {
        var (session, chips) = Replay(NonInteractive);
        Assert.Equal("Hot Reload: starting", chips[0]);
        Assert.Contains("Hot Reload: watching", chips);
        Assert.Contains("Hot Reload: applying changes", chips);
        // The rude edit: dotnet watch restarts the program itself, and the program's exit on the way is not reported as news.
        var restartNeeded = Array.FindIndex(Lines(NonInteractive), line => line.Contains("Restart is needed", StringComparison.Ordinal));
        Assert.Equal("Hot Reload: restarting", chips[restartNeeded]);
        Assert.Equal("Hot Reload: restarting", chips[restartNeeded + 1]);
        Assert.Contains(chips, chip => chip.StartsWith("Hot Reload: restarted ", StringComparison.Ordinal));
        Assert.Contains("Hot Reload: build error", chips);
        Assert.Equal(HotReloadPhase.Applied, session.Phase);
        Assert.Equal("Hot Reload: applied " + Clock(session.LastApplied!.Value), session.Chip);
        Assert.Null(session.Banner);
        Assert.False(session.RestartsOnSave);
    }

    [Fact]
    public void AStartUpBuildErrorThenAReleaseBuildThatRestartsOnSave()
    {
        var (session, chips) = Replay(PlainSymbolsReleaseBuildError);
        Assert.Contains("Hot Reload: build error", chips);
        Assert.True(session.RestartsOnSave);
        Assert.Equal("Hot Reload: restarts on save", session.Chip);
        Assert.Contains("'Optimize' property is 'True'", session.Detail, StringComparison.Ordinal);
        Assert.Null(session.Banner);
    }

    [Fact]
    public void AnExitOffersARestartUntilTheProgramIsBackAndAWarningThatNeedsARestartShowsTheBanner()
    {
        var session = new HotReloadSession();
        var lines = Lines(ExitAndRestartWarnings);
        var now = Start;
        string? BannerAfter(string contains)
        {
            foreach (var line in lines.SkipWhile(line => !line.Contains(contains, StringComparison.Ordinal)).Take(1)) session.Apply(DotnetWatchOutput.Classify(line), now = now.AddSeconds(1));
            return session.Banner;
        }
        Assert.Null(BannerAfter("Waiting for changes"));
        Assert.Null(BannerAfter("Exited with error code 3"));
        Assert.Equal("Hot Reload: app exited", session.Chip);
        Assert.Equal("The app exited with code 3. Save a change to start it again, or restart it now.", BannerAfter("Waiting for a file to change"));

        // A save started it again.
        session.Apply(DotnetWatchOutput.Classify("dotnet watch ⌚ Waiting for changes"), now = now.AddSeconds(1));
        Assert.Null(session.Banner);
        Assert.Equal("Hot Reload: watching", session.Chip);

        Assert.Equal("Some saved changes take effect only after a restart.", BannerAfter("ENC0118"));
        Assert.Equal("Hot Reload: restart needed", session.Chip);
        Assert.Contains("ENC0118", session.Detail, StringComparison.Ordinal);
        session.Dismiss();
        Assert.Null(session.Banner);
        Assert.Equal("Hot Reload: watching", session.Chip);

        // The unsupported change: dotnet watch restarts the program and the chip says when.
        Assert.Null(BannerAfter("ENC0053"));
        Assert.Contains("ENC0053", session.Detail, StringComparison.Ordinal);
        BannerAfter("Restarting application");
        session.Apply(DotnetWatchOutput.Classify("dotnet watch ⌚ [HrApp (net10.0)] Exited"), now = now.AddSeconds(1));
        Assert.Equal("Hot Reload: restarting", session.Chip);
        session.Apply(DotnetWatchOutput.Classify("dotnet watch ⌚ Waiting for changes"), now = now.AddSeconds(1));
        Assert.Equal("Hot Reload: restarted " + Clock(now), session.Chip);
    }

    [Fact]
    public void ApplyReportsWhetherAnythingShownChanged()
    {
        var session = new HotReloadSession();
        Assert.False(session.Apply(DotnetWatchOutput.Classify("tick"), Start));
        Assert.True(session.Apply(DotnetWatchOutput.Classify("dotnet watch ⌚ Waiting for changes"), Start));
        Assert.False(session.Apply(DotnetWatchOutput.Classify("dotnet watch ⌚ Waiting for changes"), Start));
    }

    [Theory]
    [InlineData("dotnet watch ❌ /work/HrApp/Program.cs(7,62): error CS0103: The name 'undefinedName' does not exist in the current context", "/work/HrApp/Program.cs", 7, "CS0103")]
    [InlineData("dotnet watch ⚠ [HrApp (net10.0)] Attempted to invoke lambda or local function with an unsupported change made while the application is running: /work/HrApp/Program.cs(7,13): error ENC0053: Changing the parameters of local function requires restarting the application.", "/work/HrApp/Program.cs", 7, "ENC0053")]
    [InlineData("/work/HrApp/Program.cs(1,123): error CS0103: The name 'missing' does not exist in the current context [/work/HrApp/HrApp.csproj]", "/work/HrApp/Program.cs", 1, "CS0103")]
    public void DiagnosticsAreReadWithoutTheWatchPrefix(string line, string path, int lineNumber, string code)
    {
        // The project folder is always a full path in the IDE. "/work/HrApp" is one on Linux but has no drive on Windows,
        // where a path cannot be resolved against it.
        var diagnostic = BuildService.ParseDiagnostic(DotnetWatchOutput.Body(line), Path.GetFullPath("/work/HrApp"));
        Assert.NotNull(diagnostic);
        Assert.Equal((Path.GetFullPath(path), lineNumber, code, "Error"), (diagnostic.Path, diagnostic.Line, diagnostic.Id, diagnostic.Severity));
    }

    [Fact]
    public void TheWatchCommandCarriesTheRunChoices()
    {
        var request = new BuildRequest("/work/My App/App.csproj", BuildOperation.Run, "Release", "net10.0-windows", "Second profile", "--flag \"two words\"");
        Assert.Equal(["watch", "run", "--non-interactive", "--project", "/work/My App/App.csproj", "--configuration", "Release", "--framework", "net10.0-windows",
            "--launch-profile", "Second profile", "--", "--flag", "two words"], BuildService.CreateWatchArguments(request));
        Assert.Equal(["watch", "run", "--non-interactive", "--project", "/work/App.csproj", "--configuration", "Debug"], BuildService.CreateWatchArguments(new BuildRequest("/work/App.csproj")));
        Assert.Equal("1", DotnetWatchOutput.Environment["DOTNET_WATCH_SUPPRESS_EMOJIS"]);
    }

    /// <summary>
    /// Feeds the lines to an Error List as Run with Hot Reload fills it (cleared at each new build, each error once) and records the
    /// error messages it holds after each line.
    /// </summary>
    private static List<string[]> ErrorListAfterEachLine(string text)
    {
        var builds = new DotnetWatchBuildBoundaries();
        var errors = new List<WorkspaceDiagnostic>();
        var seen = new HashSet<WorkspaceDiagnostic>();
        var after = new List<string[]>();
        foreach (var line in Lines(text))
        {
            if (builds.StartsNewBuild(DotnetWatchOutput.Classify(line)))
            {
                errors.Clear();
                seen.Clear();
            }
            if (BuildService.ParseDiagnostic(DotnetWatchOutput.Body(line), "/work/HrApp") is { } diagnostic && seen.Add(diagnostic)) errors.Add(diagnostic);
            after.Add(errors.Select(error => error.Message).ToArray());
        }
        return after;
    }

    private static int IndexOf(string text, string contains, int occurrence = 1) =>
        Lines(text).Select((line, index) => (line, index)).Where(pair => pair.line.Contains(contains, StringComparison.Ordinal)).ElementAt(occurrence - 1).index;

    [Fact]
    public void AFixedStartUpBuildClearsItsErrorsAndAFailedOneShowsOnlyItsOwn()
    {
        var errors = ErrorListAfterEachLine(StartUpBuildFailsTwiceThenSucceeds);
        // The failed build's errors stay while the watcher waits for the fix, the wait line included.
        var firstWait = IndexOf(StartUpBuildFailsTwiceThenSucceeds, "Fix the error");
        Assert.Contains("'missing'", Assert.Single(errors[firstWait]), StringComparison.Ordinal);
        // The save that still does not compile replaces them with its own.
        var secondWait = IndexOf(StartUpBuildFailsTwiceThenSucceeds, "Fix the error", 2);
        Assert.Empty(errors[firstWait + 1]);
        Assert.Contains("'missing2'", Assert.Single(errors[secondWait]), StringComparison.Ordinal);
        // The fix builds and starts the program without a "File updated" line; nothing stale remains.
        Assert.Empty(errors[secondWait + 1]);
        Assert.Empty(errors[^1]);

        var (_, chips) = Replay(StartUpBuildFailsTwiceThenSucceeds);
        Assert.Equal("Hot Reload: build error", chips[secondWait]);
        Assert.Equal("Hot Reload: watching", chips[^1]);
    }

    [Fact]
    public void AReleaseStartUpBuildThatIsFixedLeavesNoErrors()
    {
        var errors = ErrorListAfterEachLine(PlainSymbolsReleaseBuildError);
        Assert.Single(errors[IndexOf(PlainSymbolsReleaseBuildError, "Fix the error")]);
        Assert.Empty(errors[^1]);
    }

    [Fact]
    public void AHotBuildErrorStaysUntilTheNextSaveAndEachSaveOrStartBeginsANewBuild()
    {
        var errors = ErrorListAfterEachLine(NonInteractive);
        var hotError = IndexOf(NonInteractive, "undefinedName");
        Assert.Contains("'undefinedName'", Assert.Single(errors[hotError]), StringComparison.Ordinal);
        // The program's own output after the failed change does not clear it; the next save does.
        Assert.Single(errors[hotError + 1]);
        Assert.Empty(errors[^1]);

        var builds = new DotnetWatchBuildBoundaries();
        var starts = Lines(NonInteractive).Where(line => builds.StartsNewBuild(DotnetWatchOutput.Classify(line))).ToArray();
        Assert.Equal(5, starts.Length);
        Assert.StartsWith("dotnet watch 🔥 Hot reload enabled", starts[0], StringComparison.Ordinal);
        Assert.All(starts.Skip(1), line => Assert.Contains("File updated", line, StringComparison.Ordinal));
    }

    [Fact]
    public void TheBuildAfterTheProgramEndedOnItsOwnIsANewBuild()
    {
        var builds = new DotnetWatchBuildBoundaries();
        var lines = Lines(ExitAndRestartWarnings);
        var starts = lines.Select((line, index) => (index, starts: builds.StartsNewBuild(DotnetWatchOutput.Classify(line)))).Where(pair => pair.starts).Select(pair => lines[pair.index]).ToArray();
        Assert.Equal(["  Determining projects to restore...", "dotnet watch ⌚ File updated: ./Program.cs"], starts);
    }
}
