using System.ComponentModel;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// A process that the debugger can attach to.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="process">The process.</param>
internal sealed class ProcessAutomation(IAutomation automation, System.Diagnostics.Process process) : AutomationObject(automation)
{
    // It is asked for only when needed, because Windows takes its time for it.
    private readonly Lazy<string> _name = new(() => Read(process));

    public EnvDTE.Debugger Parent => DTE.Debugger;

    public int ProcessID { get; } = process.Id;

    public string Name => _name.Value;

    public void Attach() => UiWait.For(() => Automation.Ide.Debugger.AttachAsync(ProcessID));

    public void Attach2(object Engines) => Attach();

    public void Detach(bool WaitForBreakOrEnd = true) => WhenDebugged(debugger => debugger.DetachAll());

    public void Break(bool WaitForBreakMode = true) => WhenDebugged(debugger => debugger.Break(WaitForBreakMode));

    public void Terminate(bool WaitForBreakOrEnd = true) => WhenDebugged(debugger => debugger.TerminateAll());

    // The debugger has one program at a time. What an extension asks of another process must not reach that one.
    private void WhenDebugged(Action<EnvDTE.Debugger> act)
    {
        if (Automation.Ide.Debugger.ProcessId != ProcessID)
        {
            throw new InvalidOperationException($"{Name} isn't being debugged.");
        }

        act(Parent);
    }

    private static string Read(System.Diagnostics.Process process)
    {
        try
        {
            return process.MainModule?.FileName ?? process.ProcessName;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // The system doesn't tell the file of every process, and one that has ended has no name at all.
            return $"{process.Id}";
        }
    }
}
