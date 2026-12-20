namespace WpfStudio.Core.Run;

/// <summary>What a line of <c>dotnet watch</c> output says happened.</summary>
public enum DotnetWatchLineKind
{
    /// <summary>The program's own output, build output, or a watch message that changes nothing here.</summary>
    Other,
    /// <summary>Hot Reload is on and the first build is about to start.</summary>
    Started,
    /// <summary>The program runs and the watcher waits for a saved change.</summary>
    Watching,
    /// <summary>A watched file was saved, added or deleted.</summary>
    ChangeDetected,
    /// <summary>The saved changes were applied to the running program.</summary>
    Applied,
    /// <summary>A change cannot be applied while the program runs (a rude edit); without a console to ask, dotnet watch restarts it.</summary>
    RestartNeeded,
    /// <summary>The program is being stopped and started again.</summary>
    Restarting,
    /// <summary>A change was applied but may only take effect after a restart, or Hot Reload stopped applying changes to this process.</summary>
    RestartSuggested,
    /// <summary>The saved code does not compile; nothing was applied.</summary>
    BuildError,
    /// <summary>The program process ended.</summary>
    Exited,
    /// <summary>The program ended on its own and the watcher waits for a saved change to start it again.</summary>
    WaitingAfterExit,
    /// <summary>The project cannot be hot reloaded (for example a Release build); the watcher restarts it on every saved change.</summary>
    NoHotReload,
}

/// <summary>One classified line. <paramref name="Message"/> is the text after the <c>dotnet watch</c> prefix, its symbol and any <c>[Project (tfm)]</c>.</summary>
public sealed record DotnetWatchLine(DotnetWatchLineKind Kind, string Message, string? Project, bool FromWatcher, int? ExitCode = null);

/// <summary>
/// Reads <c>dotnet watch</c> output (.NET SDK 8 to 10). Its messages start with "dotnet watch", then a symbol that is an emoji, or
/// ":" when DOTNET_WATCH_SUPPRESS_EMOJIS is set, or replacement characters when the console's code page has no emoji, then the text.
/// Only the text is matched, and a line nothing here knows is <see cref="DotnetWatchLineKind.Other"/>, so a reworded message costs a
/// status update, never the run.
/// </summary>
public static class DotnetWatchOutput
{
    private const string Prefix = "dotnet watch";

    /// <summary>The environment the IDE starts <c>dotnet watch</c> with: plain symbols, because a redirected console on Windows may not encode emoji.</summary>
    public static IReadOnlyDictionary<string, string> Environment { get; } = new Dictionary<string, string> { ["DOTNET_WATCH_SUPPRESS_EMOJIS"] = "1" };

    public static DotnetWatchLine Classify(string line)
    {
        var text = line.TrimEnd();
        var trimmed = text.TrimStart();
        if (!trimmed.StartsWith(Prefix, StringComparison.Ordinal) || (trimmed.Length > Prefix.Length && trimmed[Prefix.Length] != ' ')) return new(DotnetWatchLineKind.Other, text, null, false);
        var index = Prefix.Length;
        // Skip the symbol: whatever is not plain printable ASCII, plus ':' and '?', which stand in for it.
        while (index < trimmed.Length && (trimmed[index] is ' ' or ':' or '?' or '\t' || trimmed[index] > '~')) index++;
        var message = trimmed[index..].Trim();
        string? project = null;
        if (message.StartsWith('[') && message.IndexOf("] ", StringComparison.Ordinal) is var close and > 0)
        {
            project = message[1..close];
            message = message[(close + 2)..].TrimStart();
        }
        var (kind, exitCode) = KindOf(message);
        return new(kind, message, project, true, exitCode);
    }

    private static (DotnetWatchLineKind Kind, int? ExitCode) KindOf(string message)
    {
        bool Starts(string value) => message.StartsWith(value, StringComparison.OrdinalIgnoreCase);
        bool Has(string value) => message.Contains(value, StringComparison.OrdinalIgnoreCase);
        if (Starts("Hot reload enabled") || Starts("Watching with Hot Reload")) return (DotnetWatchLineKind.Started, null);
        // A save that changed no code (a comment, say) leaves the program as it was.
        if (Starts("Waiting for changes") || Starts("No managed code changes to apply") || Starts("No updates applicable")) return (DotnetWatchLineKind.Watching, null);
        if (Starts("Waiting for a file to change")) return (DotnetWatchLineKind.WaitingAfterExit, null);
        if (Starts("File updated") || Starts("File added") || Starts("File deleted") || Starts("File changed")) return (DotnetWatchLineKind.ChangeDetected, null);
        if (Has("changes applied")) return (DotnetWatchLineKind.Applied, null);
        if (Starts("Unable to apply changes due to compilation errors") || Starts("Fix the error to continue") || Starts("Build failed")) return (DotnetWatchLineKind.BuildError, null);
        // A rude edit: "Restart is needed to apply the changes." and the ENCxxxx error that says why.
        if (Starts("Restart is needed") || Has("requires restarting the application")) return (DotnetWatchLineKind.RestartNeeded, null);
        if (Starts("Restarting")) return (DotnetWatchLineKind.Restarting, null);
        // Changes that were applied but take effect on the next start, or a process Hot Reload gave up on.
        if (Has("until the application is restarted") || Starts("Hot reload suspended") || Starts("Previous changes failed to apply") || Has("Further changes won't be applied"))
            return (DotnetWatchLineKind.RestartSuggested, null);
        if (Starts("Project does not support Hot Reload") || Has("does not support Hot Reload") || Starts("Hot Reload disabled")) return (DotnetWatchLineKind.NoHotReload, null);
        if (Starts("Exited with error code") && int.TryParse(message["Exited with error code".Length..].Trim().TrimEnd('.'), out var code)) return (DotnetWatchLineKind.Exited, code);
        if (Starts("Exited") || Starts("Process crashed")) return (DotnetWatchLineKind.Exited, null);
        // An error line of a failed hot build, such as "Program.cs(7,62): error CS0103: …".
        if (Has(": error ")) return (DotnetWatchLineKind.BuildError, null);
        return (DotnetWatchLineKind.Other, null);
    }

    /// <summary>
    /// The text of a watch line without its prefix, for reading diagnostics such as "path(7,62): error CS0103: …" out of it. A sentence
    /// before the path ("Attempted to invoke … while the application is running: path(7,13): error ENC0053: …") is left out too.
    /// </summary>
    public static string Body(string line)
    {
        if (Classify(line) is not { FromWatcher: true } classified) return line;
        var message = classified.Message;
        var at = message.IndexOf(".cs(", StringComparison.OrdinalIgnoreCase);
        var start = at > 0 ? message.LastIndexOf(": ", at, StringComparison.Ordinal) : -1;
        return start >= 0 ? message[(start + 2)..] : message;
    }
}

/// <summary>
/// Where the builds of one <c>dotnet watch</c> run begin, for an Error List that holds the errors of the latest build only. A saved
/// change says so ("File updated"), but a build that follows a wait for a save does not: after a failed build ("Fix the error to
/// continue") or after the program ended on its own ("Waiting for a file to change"), the save just starts the next build. So the
/// line after such a wait begins a new build too. The errors printed before the wait belong to the build that is still current
/// and are never what a boundary clears. Not thread-safe; feed it every line in order.
/// </summary>
public sealed class DotnetWatchBuildBoundaries
{
    private bool _waitingForSave;

    /// <summary>True when <paramref name="line"/> is the first of a new build or change, so the errors shown so far no longer hold.</summary>
    public bool StartsNewBuild(DotnetWatchLine line)
    {
        var starts = _waitingForSave || line.Kind is DotnetWatchLineKind.Started or DotnetWatchLineKind.ChangeDetected;
        _waitingForSave = line.Kind == DotnetWatchLineKind.WaitingAfterExit
            || (line.Kind == DotnetWatchLineKind.BuildError && line.Message.StartsWith("Fix the error", StringComparison.OrdinalIgnoreCase));
        return starts;
    }
}

/// <summary>Where a Hot Reload run stands, for the status chip.</summary>
public enum HotReloadPhase { Starting, Watching, Applying, Applied, BuildError, Restarting, RestartSuggested, Exited }

/// <summary>
/// The state of one Hot Reload run, folded from its <c>dotnet watch</c> output: the chip's text and the banner that asks for a
/// restart. Not thread-safe; the shell feeds it on the UI thread.
/// </summary>
public sealed class HotReloadSession
{
    private bool _restartingAfterRudeEdit;

    public HotReloadPhase Phase { get; private set; } = HotReloadPhase.Starting;
    /// <summary>When saved changes were last applied to the running program.</summary>
    public DateTimeOffset? LastApplied { get; private set; }
    /// <summary>When dotnet watch last restarted the program to apply a change it could not apply in place.</summary>
    public DateTimeOffset? LastRestarted { get; private set; }
    /// <summary>Hot Reload is off for this project (for example an optimized build); every saved change restarts the program.</summary>
    public bool RestartsOnSave { get; private set; }
    /// <summary>Why the program should be restarted, while the banner shows; null otherwise.</summary>
    public string? Banner { get; private set; }
    /// <summary>The latest reason dotnet watch gave for a change that needs a restart, for the chip's tooltip.</summary>
    public string? Detail { get; private set; }
    public int? ExitCode { get; private set; }

    /// <summary>Folds one line in; true when anything shown changed.</summary>
    public bool Apply(DotnetWatchLine line, DateTimeOffset now)
    {
        var before = (Phase, LastApplied, LastRestarted, RestartsOnSave, Banner, Detail, ExitCode);
        switch (line.Kind)
        {
            case DotnetWatchLineKind.Started:
                Phase = HotReloadPhase.Starting;
                break;
            case DotnetWatchLineKind.Watching:
                if (_restartingAfterRudeEdit || Phase == HotReloadPhase.Restarting)
                {
                    LastRestarted = now;
                    _restartingAfterRudeEdit = false;
                }
                // The program started again after it exited, so the banner that offered to start it goes.
                if (Phase == HotReloadPhase.Exited) Banner = null;
                Phase = HotReloadPhase.Watching;
                ExitCode = null;
                break;
            case DotnetWatchLineKind.ChangeDetected:
                if (Phase != HotReloadPhase.Exited) Phase = HotReloadPhase.Applying;
                break;
            case DotnetWatchLineKind.Applied:
                Phase = HotReloadPhase.Applied;
                LastApplied = now;
                break;
            case DotnetWatchLineKind.BuildError:
                Phase = HotReloadPhase.BuildError;
                break;
            case DotnetWatchLineKind.RestartNeeded:
                // Run without a console to ask, dotnet watch restarts the program itself; the chip says so until it is back.
                _restartingAfterRudeEdit = true;
                Phase = HotReloadPhase.Restarting;
                Banner = null;
                if (line.Message.Contains("ENC", StringComparison.Ordinal) || line.Message.Contains("requires restarting", StringComparison.OrdinalIgnoreCase)) Detail = line.Message;
                break;
            case DotnetWatchLineKind.Restarting:
                Phase = HotReloadPhase.Restarting;
                Banner = null;
                break;
            case DotnetWatchLineKind.RestartSuggested:
                Phase = HotReloadPhase.RestartSuggested;
                Detail = line.Message;
                Banner = "Some saved changes take effect only after a restart.";
                break;
            case DotnetWatchLineKind.Exited:
                ExitCode = line.ExitCode;
                // The program also exits on the way to a restart; only an exit nobody asked for is news.
                if (Phase != HotReloadPhase.Restarting && !_restartingAfterRudeEdit) Phase = HotReloadPhase.Exited;
                break;
            case DotnetWatchLineKind.WaitingAfterExit:
                Phase = HotReloadPhase.Exited;
                _restartingAfterRudeEdit = false;
                Banner = ExitCode is { } code and not 0 ? $"The app exited with code {code}. Save a change to start it again, or restart it now." : "The app exited. Save a change to start it again, or restart it now.";
                break;
            case DotnetWatchLineKind.NoHotReload:
                RestartsOnSave = true;
                Detail = line.Message;
                break;
        }
        return before != (Phase, LastApplied, LastRestarted, RestartsOnSave, Banner, Detail, ExitCode);
    }

    /// <summary>Hides the banner until something else asks for a restart.</summary>
    public void Dismiss()
    {
        Banner = null;
        if (Phase == HotReloadPhase.RestartSuggested) Phase = HotReloadPhase.Watching;
    }

    /// <summary>The chip's text, such as "Hot Reload: applied 14:02:11". Times are shown in the local time zone.</summary>
    public string Chip => "Hot Reload: " + Phase switch
    {
        HotReloadPhase.Starting => "starting",
        HotReloadPhase.Watching when RestartsOnSave => "restarts on save",
        HotReloadPhase.Watching when LastRestarted is { } restarted && (LastApplied is null || restarted >= LastApplied) => "restarted " + Clock(restarted),
        HotReloadPhase.Watching when LastApplied is { } applied => "applied " + Clock(applied),
        HotReloadPhase.Watching => "watching",
        HotReloadPhase.Applying => "applying changes",
        HotReloadPhase.Applied => "applied " + Clock(LastApplied!.Value),
        HotReloadPhase.BuildError => "build error",
        HotReloadPhase.Restarting => "restarting",
        HotReloadPhase.RestartSuggested => "restart needed",
        HotReloadPhase.Exited => "app exited",
        _ => "watching",
    };

    private static string Clock(DateTimeOffset time) => time.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
}
