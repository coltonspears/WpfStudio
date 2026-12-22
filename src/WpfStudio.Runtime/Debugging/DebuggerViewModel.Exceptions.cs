using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Runtime.Debugging;

/// <summary>A choice in the "which thrown exceptions" dropdown.</summary>
public sealed record ThrownScopeChoice(ThrownExceptionScope Scope, string Label);

/// <summary>Exception settings, kept per workspace with the breakpoints, and the exception the program stopped on.</summary>
public sealed partial class DebuggerViewModel
{
    private const int ExceptionsTab = 4;
    private bool loadingExceptionSettings;
    private ExceptionBreakSettings startingExceptions = ExceptionBreakSettings.Default;

    /// <summary>Stop where an exception leaves the solution's own code unhandled. On by default, as it always was.</summary>
    [ObservableProperty]
    public partial bool BreakWhenUserUnhandled { get; set; } = true;

    partial void OnBreakWhenUserUnhandledChanged(bool value) => ExceptionSettingsChanged();

    /// <summary>Which thrown exceptions stop the program while <see cref="BreakOnThrown"/> is on.</summary>
    [ObservableProperty]
    public partial ThrownExceptionScope ThrownScope { get; set; }

    partial void OnThrownScopeChanged(ThrownExceptionScope value) => ExceptionSettingsChanged();
    /// <summary>The exception types <see cref="ThrownScope"/> names, as full type names.</summary>
    public ObservableCollection<string> ExceptionTypes { get; } = [];

    [ObservableProperty]
    public partial string ExceptionTypeInput { get; set; } = "";

    [ObservableProperty]
    public partial string? SelectedExceptionType { get; set; }

    /// <summary>What the debugger in use cannot do of these settings; empty when it does them all.</summary>
    [ObservableProperty]
    public partial string ExceptionSettingsNote { get; set; } = "";

    public IReadOnlyList<string> CommonExceptionTypes => ExceptionBreakSettings.CommonTypes;

    public IReadOnlyList<ThrownScopeChoice> ThrownScopes { get; } =
    [
        new(ThrownExceptionScope.Every, "Every exception type"),
        new(ThrownExceptionScope.OnlyListed, "Only the types listed"),
        new(ThrownExceptionScope.AllButListed, "Every type but those listed")
    ];

    /// <summary>False once an adapter has said it cannot tell exception types apart; before any session it is not known, so the choice is offered.</summary>
    public bool CanFilterExceptionTypes => !AdapterCapabilities.IsKnown || AdapterCapabilities.ExceptionFilterOptions;

    public string ExceptionTypesToolTip => CanFilterExceptionTypes
        ? "Which thrown exceptions stop the program. Type names are compared exactly: a derived type is another type."
        : "The debugger in use cannot tell exception types apart: it stops on every thrown exception.";

    /// <summary>The settings as they stand, to send and to save.</summary>
    public ExceptionBreakSettings ExceptionSettings => new ExceptionBreakSettings
    {
        BreakWhenThrown = BreakOnThrown, ThrownScope = ThrownScope, Types = [.. ExceptionTypes], BreakWhenUserUnhandled = BreakWhenUserUnhandled
    }.Normalized();

    /// <summary>The exception the program last stopped on, with its inner exceptions; null when the last stop was not one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExceptionReport))]
    [NotifyPropertyChangedFor(nameof(ExceptionText))]
    public partial DebugExceptionReport? ExceptionReport { get; set; }

    public bool HasExceptionReport => ExceptionReport is not null;
    /// <summary>The stack trace of the exception, or the adapter's raw details when it sent no trace.</summary>
    public string ExceptionText => ExceptionReport is { StackTrace.Length: > 0 } report ? report.StackTrace : ExceptionDetails;

    [RelayCommand]
    private void AddExceptionType()
    {
        if (ExceptionBreakSettings.NormalizeType(ExceptionTypeInput) is not { } type)
        {
            Error = "Enter a full type name, such as System.InvalidOperationException.";
            return;
        }
        Error = "";
        ExceptionTypeInput = "";
        if (ExceptionTypes.Contains(type))
        {
            SelectedExceptionType = type;
            return;
        }
        ExceptionTypes.Add(type);
        SelectedExceptionType = type;
        // Adding a type to an empty choice means "stop on this one".
        loadingExceptionSettings = true;
        try
        {
            if (ThrownScope == ThrownExceptionScope.Every) ThrownScope = ThrownExceptionScope.OnlyListed;
            BreakOnThrown = true;
        }
        finally
        {
            loadingExceptionSettings = false;
        }
        ExceptionSettingsChanged();
    }

    [RelayCommand]
    private void RemoveExceptionType()
    {
        if (SelectedExceptionType is not { } type || !ExceptionTypes.Remove(type)) return;
        SelectedExceptionType = ExceptionTypes.FirstOrDefault();
        ExceptionSettingsChanged();
    }

    /// <summary>Saves the settings with the workspace and sends them to a running session, which applies them at once.</summary>
    private void ExceptionSettingsChanged()
    {
        if (loadingExceptionSettings) return;
        var settings = ExceptionSettings;
        store.ExceptionSettings = settings;
        _ = GuardAsync(async () =>
        {
            ExceptionSettingsNote = IsActive ? (await Requests.SetExceptionBreakpointsAsync(settings)).Note
                : AdapterCapabilities.IsKnown ? settings.ToRequest(AdapterCapabilities).Note : "";
            await store.SaveAsync();
        });
    }

    private void LoadExceptionSettings(ExceptionBreakSettings settings)
    {
        loadingExceptionSettings = true;
        try
        {
            BreakOnThrown = settings.BreakWhenThrown;
            ThrownScope = settings.ThrownScope;
            BreakWhenUserUnhandled = settings.BreakWhenUserUnhandled;
            ExceptionTypes.Clear();
            foreach (var type in settings.Types) ExceptionTypes.Add(type);
            SelectedExceptionType = null;
            ExceptionSettingsNote = "";
        }
        finally
        {
            loadingExceptionSettings = false;
        }
    }

    /// <summary>Called on the UI thread as a session starts: what it sends while starting is read now, and the last adapter's capabilities are forgotten.</summary>
    private void PrepareSessionStart()
    {
        StartCapabilities();
        startingExceptions = ExceptionSettings;
        startingFunctions = [.. FunctionBreakpoints.Select(item => item.ToModel())];
        ExceptionReport = null;
    }

    /// <summary>
    /// Runs on a pool thread while the session starts, before the program runs: sends the exception settings read when it
    /// started, and the function breakpoints. A refusal is reported beside the settings and does not stop the start; the
    /// function breakpoints are sent again once it has started, and their answers show then.
    /// </summary>
    private async Task ConfigureSessionAsync(CancellationToken cancellationToken)
    {
        var capabilities = DebugCapabilities.Read(session.Capabilities);
        var starting = new DebugRequests((command, arguments, token) => session.RequestAsync(command, arguments, token), () => capabilities);
        string note;
        try
        {
            note = (await starting.SetExceptionBreakpointsAsync(startingExceptions, cancellationToken).ConfigureAwait(false)).Note;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            note = "The debugger did not take the exception settings: " + ex.Message;
        }
        dispatcher.Post(() =>
        {
            ExceptionSettingsNote = note;
            CapabilitiesChanged();
        });
        try
        {
            await ConfigureFunctionBreakpointsAsync(starting, capabilities, startingFunctions, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
    }

    /// <summary>Reads what the adapter says about the exception a thread stopped on, and shows it.</summary>
    private async Task ShowExceptionAsync(int stoppedThread)
    {
        var body = await session.RequestAsync("exceptionInfo", new { threadId = stoppedThread });
        var info = DapMessages.ExceptionInfo(body);
        ExceptionDetails = info.ExceptionId + "\n" + info.Description + (info.Details is { } details ? "\n" + details : "");
        ExceptionReport = DebugExceptionReport.Read(body);
        SelectedTab = ExceptionsTab;
    }
}
