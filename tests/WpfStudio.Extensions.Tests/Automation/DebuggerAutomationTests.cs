using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Debugging;
using WpfStudio.Extensions.Tests.Host;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Automation;

/// <summary>
/// The debugger as packages see it.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class DebuggerAutomationTests(UiThread ui)
{
    [Fact]
    public Task PausedProgramCanBeRead() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Debugger.Pause = PauseReason.Step;
        var debugger = host.Service<SDTE, DTE>().Debugger;

        Assert.Equal(dbgDebugMode.dbgBreakMode, debugger.CurrentMode);
        Assert.Equal(dbgEventReason.dbgEventReasonStep, debugger.LastBreakReason);
        Assert.Equal(2, debugger.CurrentThread.StackFrames.Count);
        var frame = Assert.IsAssignableFrom<EnvDTE90a.StackFrame2>(debugger.CurrentStackFrame);
        Assert.Equal(("App.Shop.Sell()", @"C:\App\Shop.cs", 12U, "C#"), (frame.FunctionName, frame.FileName, frame.LineNumber, frame.Language));
        var order = frame.Locals.Item("order");
        Assert.Equal(("App.Order", "12"), (order.Type, order.DataMembers.Item(1).Value));
        Assert.Equal("2", debugger.GetExpression("1 + 1").Value);
        Assert.False(debugger.GetExpression("nothing").IsValidValue);
    });

    [Fact]
    public Task BreakpointsCanBeSetAndChanged() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var breakpoints = host.Service<SDTE, DTE>().Debugger.Breakpoints;

        var added = breakpoints.Add(File: @"C:\App\Shop.cs", Line: 12, Condition: "total > 5", HitCount: 3, HitCountType: dbgHitCountType.dbgHitCountTypeMultiple);
        var breakpoint = added.Item(1);
        breakpoint.Enabled = false;

        Assert.Equal(new IdeBreakpoint(@"C:\App\Shop.cs", 12) { Condition = "total > 5", HitRule = "%3", IsEnabled = false }, Assert.Single(host.Debugger.Breakpoints));
        Assert.Equal((3, dbgHitCountType.dbgHitCountTypeMultiple, false), (breakpoint.HitCountTarget, breakpoint.HitCountType, breakpoint.Enabled));
        Assert.Throws<NotSupportedException>(() => breakpoints.Add(Function: "App.Shop.Sell"));
        breakpoints.Item(1).Delete();
        Assert.Equal(0, breakpoints.Count);
    });

    [Fact]
    public Task ModeChangesAreTold() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var events = host.Service<SDTE, DTE>().Events.DebuggerEvents;
        var service = host.Service<SVsShellDebugger, IVsDebugger>();
        var sink = new Sink();
        events.OnEnterRunMode += reason => sink.Calls.Add($"run {reason}");
        events.OnEnterBreakMode += (dbgEventReason reason, out dbgExecutionAction action) =>
        {
            action = dbgExecutionAction.dbgExecutionActionDefault;
            sink.Calls.Add($"break {reason}");
        };
        events.OnEnterDesignMode += reason => sink.Calls.Add($"design {reason}");
        Assert.Equal(0, service.AdviseDebuggerEvents(sink, out var cookie));

        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { IsDebugging = true }));
        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { IsDebugging = true, Pause = PauseReason.Breakpoint }));
        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { IsDebugging = true, Pause = PauseReason.Breakpoint, SelectedPath = "x" }));
        var modes = new DBGMODE[1];
        Assert.Equal(0, service.GetMode(modes));
        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { IsDebugging = true }));
        Assert.Equal(0, service.UnadviseDebuggerEvents(cookie));
        host.Messenger.Send(new IdeStateChangedMessage(new IdeState()));

        Assert.Equal(DBGMODE.DBGMODE_Break, modes[0]);
        Assert.Equal(
            [
                "DBGMODE_Break", "DBGMODE_Run", "DBGMODE_Run", "break dbgEventReasonBreakpoint", "design dbgEventReasonStopDebugging",
                "run dbgEventReasonGo", "run dbgEventReasonLaunchProgram"
            ],
            sink.Calls.Order(StringComparer.Ordinal));
    });

    [Fact]
    public Task ProcessesCanBeAttachedTo() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        var own = host.Service<SDTE, DTE>().Debugger.LocalProcesses.Cast<Process>().Single(process => process.ProcessID == Environment.ProcessId);
        own.Attach();

        Assert.Equal(Environment.ProcessPath, own.Name);
        Assert.Equal([Environment.ProcessId], host.Debugger.Attached);
    });

    [Fact]
    public Task DebuggedProcessIsFoundAndLetGo() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Debugger.ProcessId = Environment.ProcessId;
        var debugger = host.Service<SDTE, DTE>().Debugger;

        var debugged = Assert.Single(debugger.DebuggedProcesses.Cast<Process>());
        debugged.Detach();

        Assert.Equal(Environment.ProcessId, debugged.ProcessID);
        Assert.Equal(Environment.ProcessId, debugger.CurrentProcess.ProcessID);
        Assert.Contains("run Debug.DetachAll", host.Ide.Calls);
    });

    [Theory]
    [InlineData(null)]
    [InlineData(int.MaxValue)]
    public Task ProcessThatIsNotThereIsNotDebugged(int? id) => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Debugger.ProcessId = id;
        var debugger = host.Service<SDTE, DTE>().Debugger;

        Assert.Empty(debugger.DebuggedProcesses);
        Assert.Null(debugger.CurrentProcess);
    });

    [Fact]
    public Task OtherProcessCanNotBeEnded() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var other = host
            .Service<SDTE, DTE>()
            .Debugger.LocalProcesses.Cast<Process>()
            .Single(process => process.ProcessID == Environment.ProcessId);

        Assert.Throws<InvalidOperationException>(() => other.Terminate());
        Assert.DoesNotContain("run Debug.StopDebugging", host.Ide.Calls);
    });

    private sealed class Sink : IVsDebuggerEvents
    {
        public List<string> Calls { get; } = [];

        public int OnModeChange(DBGMODE dbgmodeNew)
        {
            Calls.Add($"{dbgmodeNew}");

            return 0;
        }
    }
}
