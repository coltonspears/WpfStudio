using EnvDTE;
using WpfStudio.Extensibility.Ide.Debugging;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// The thread that is paused.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="thread">The thread.</param>
internal sealed class ThreadAutomation(IAutomation automation, IdeThread thread) : AutomationObject(automation)
{
    private readonly Lazy<StackFrames> _frames = new(() => Read(automation));

    public EnvDTE.Debugger Parent => DTE.Debugger;

    public int ID => thread.Id;

    public string Name => thread.Name;

    public bool IsAlive => true;

    public StackFrames StackFrames => _frames.Value;

    private static StackFrames Read(IAutomation automation)
    {
        var stack = UiWait.For(automation.Ide.Debugger.ReadStackAsync) ?? [];
        List<StackFrame> frames = [.. stack.Select((frame, depth) => (StackFrame)PartialObject.Of<EnvDTE90a.StackFrame2>(new StackFrameAutomation(automation, frame, depth)))];

        return PartialObject.Of<StackFrames>(new FixedList<StackFrame>(automation, frames, frame => frame.FunctionName));
    }
}
