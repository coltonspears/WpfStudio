using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Net;

namespace WpfStudio.Runtime.Terminal;

public sealed record TerminalShell(string Name, string Executable, string Arguments);

/// <summary>One tab of the terminal pane: an interactive shell, or a task's program.</summary>
public sealed partial class TerminalSessionViewModel(string title, ConPtySession session, string? taskLabel = null) : ObservableObject
{
    [ObservableProperty]
    public partial string Title { get; set; } = title;

    public ConPtySession Session { get; } = session;
    /// <summary>The task this tab runs; null for a shell.</summary>
    public string? TaskLabel { get; } = taskLabel;
    public bool IsTask => TaskLabel is not null;
}

/// <summary>A task program for its own terminal tab. <paramref name="Replacing"/> is a finished tab of the same task, which the new one takes the place of.</summary>
public sealed record TerminalTaskStart(string TaskLabel, string Title, string Executable, string Arguments, string WorkingDirectory,
    IReadOnlyDictionary<string, string>? Environment = null, Action<byte[]>? ObserveOutput = null, TerminalSessionViewModel? Replacing = null);

public sealed partial class TerminalViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IUiDispatcher dispatcher;
    private readonly Func<IReadOnlyDictionary<string, string>?>? sharedEnvironment;
    private readonly Dictionary<ConPtySession, Action<string>> errorHandlers = [];
    private readonly Lock errorHandlersGate = new();
    private int sequence;
    private int disposed;

    /// <param name="sharedEnvironment">
    /// Variables every tab gets, such as the proxy in Settings › Network. Read off the UI thread as each program starts, so a
    /// change applies to the next one; a task's own variables win over them.
    /// </param>
    public TerminalViewModel(IUiDispatcher dispatcher, Func<IReadOnlyDictionary<string, string>?>? sharedEnvironment = null)
    {
        this.dispatcher = dispatcher;
        this.sharedEnvironment = sharedEnvironment;
        var pwsh = FindExecutable("pwsh.exe");
        if (pwsh is not null) Shells.Add(new TerminalShell("PowerShell 7", pwsh, "-NoLogo"));
        var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        if (File.Exists(powershell)) Shells.Add(new TerminalShell("Windows PowerShell", powershell, "-NoLogo"));
        Shells.Add(new TerminalShell("Command Prompt", Environment.GetEnvironmentVariable("COMSPEC") ?? Path.Combine(Environment.SystemDirectory, "cmd.exe"), ""));
        SelectedShell = Shells[0];
    }

    public ObservableCollection<TerminalShell> Shells { get; } = [];
    public ObservableCollection<TerminalSessionViewModel> Sessions { get; } = [];

    [ObservableProperty]
    public partial TerminalShell? SelectedShell { get; set; }

    [ObservableProperty]
    public partial TerminalSessionViewModel? SelectedSession { get; set; }

    [ObservableProperty]
    public partial string WorkingDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [ObservableProperty]
    public partial string Error { get; set; } = "";

    [RelayCommand]
    private async Task NewSessionAsync()
    {
        if (Volatile.Read(ref disposed) != 0) return;
        TerminalShell? shell = null;
        string directory = "";
        await dispatcher.InvokeAsync(() =>
        {
            if (Volatile.Read(ref disposed) != 0) return;
            shell = SelectedShell;
            directory = WorkingDirectory;
            Error = "";
        });
        if (shell is null) return;
        try
        {
            var session = await Task.Run(() => new ConPtySession(shell.Executable, shell.Arguments, directory, new ConPtyOptions { Environment = SharedEnvironment() }));
            if (Volatile.Read(ref disposed) != 0)
            {
                await session.DisposeAsync();
                return;
            }
            AttachSession(session);
            bool accepted = false;
            await dispatcher.InvokeAsync(() =>
            {
                if (Volatile.Read(ref disposed) != 0) return;
                var viewModel = new TerminalSessionViewModel($"{shell.Name} {++sequence}", session);
                Sessions.Add(viewModel);
                SelectedSession = viewModel;
                accepted = true;
            });
            if (!accepted)
            {
                DetachSession(session);
                await session.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            await dispatcher.InvokeAsync(() => Error = ex.Message);
        }
    }

    /// <summary>
    /// Starts a task's program in a new tab and selects it. Output keeps flowing while the tab has never been shown, so a
    /// task in the background is not held up by a renderer that does not exist yet. Null when the terminal was disposed.
    /// </summary>
    public async Task<TerminalSessionViewModel?> StartTaskAsync(TerminalTaskStart start)
    {
        if (Volatile.Read(ref disposed) != 0) return null;
        var session = await Task.Run(() =>
        {
            var options = new ConPtyOptions { Environment = ProxyEnvironment.Merge(SharedEnvironment(), start.Environment), ObserveOutput = start.ObserveOutput, KeepOutputFlowing = true };
            return new ConPtySession(start.Executable, start.Arguments, start.WorkingDirectory, options);
        });
        AttachSession(session);
        TerminalSessionViewModel? accepted = null;
        TerminalSessionViewModel? replaced = null;
        await dispatcher.InvokeAsync(() =>
        {
            if (Volatile.Read(ref disposed) != 0) return;
            accepted = new TerminalSessionViewModel(start.Title, session, start.TaskLabel);
            var index = start.Replacing is { } previous ? Sessions.IndexOf(previous) : -1;
            if (index >= 0)
            {
                replaced = start.Replacing;
                Sessions[index] = accepted;
            }
            else Sessions.Add(accepted);
            SelectedSession = accepted;
            Error = "";
        });
        if (accepted is null)
        {
            DetachSession(session);
            await session.DisposeAsync();
            return null;
        }
        if (replaced is not null)
        {
            DetachSession(replaced.Session);
            await replaced.Session.DisposeAsync();
        }
        return accepted;
    }

    /// <summary>Closes a tab, ending its program.</summary>
    public async Task CloseAsync(TerminalSessionViewModel tab)
    {
        var removed = false;
        await dispatcher.InvokeAsync(() =>
        {
            removed = Sessions.Remove(tab);
            if (removed && (SelectedSession is null || ReferenceEquals(SelectedSession, tab))) SelectedSession = Sessions.LastOrDefault();
        });
        if (removed)
        {
            DetachSession(tab.Session);
            await tab.Session.DisposeAsync();
        }
    }

    [RelayCommand]
    private async Task CloseSessionAsync()
    {
        TerminalSessionViewModel? selected = null;
        await dispatcher.InvokeAsync(() =>
        {
            selected = SelectedSession;
            if (selected is null) return;
            Sessions.Remove(selected);
            SelectedSession = Sessions.LastOrDefault();
        });
        if (selected is not null)
        {
            DetachSession(selected.Session);
            await selected.Session.DisposeAsync();
        }
    }

    [RelayCommand]
    private async Task InterruptAsync()
    {
        if (SelectedSession is not { } selected) return;
        try
        {
            await selected.Session.WriteAsync("\u0003");
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        TerminalSessionViewModel[] sessions = [];
        Task[] pendingOperations = [];
        await dispatcher.InvokeAsync(() =>
        {
            sessions = Sessions.ToArray();
            Sessions.Clear();
            SelectedSession = null;
            pendingOperations = new[] { NewSessionCommand.ExecutionTask, CloseSessionCommand.ExecutionTask }.OfType<Task>().ToArray();
        }).ConfigureAwait(false);
        // A creation already running observes disposed and tears down its new process before returning.
        await Task.WhenAll(pendingOperations).ConfigureAwait(false);
        foreach (var session in sessions)
        {
            DetachSession(session.Session);
            await session.Session.DisposeAsync();
        }
    }

    private void AttachSession(ConPtySession session)
    {
        Action<string> handler = value => dispatcher.Post(() => Error = value);
        lock (errorHandlersGate) errorHandlers[session] = handler;
        session.Error += handler;
    }

    private void DetachSession(ConPtySession session)
    {
        Action<string>? handler;
        lock (errorHandlersGate)
        {
            if (!errorHandlers.Remove(session, out handler)) return;
        }
        session.Error -= handler;
    }

    /// <summary>The shared variables for a program starting now. One that cannot be read leaves the program WpfStudio's own environment rather than keep it from starting.</summary>
    private IReadOnlyDictionary<string, string>? SharedEnvironment()
    {
        try
        {
            return sharedEnvironment?.Invoke();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static string? FindExecutable(string name) => FindExecutableInPath(name, Environment.GetEnvironmentVariable("PATH"));

    internal static string? FindExecutableInPath(string name, string? pathValue)
    {
        foreach (var segment in (pathValue ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var directory = segment.Trim('"').Trim();
            if (directory.Length == 0) continue;
            string candidate;
            try
            {
                candidate = Path.Combine(directory, name);
            }
            catch (ArgumentException)
            {
                continue;
            }
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
