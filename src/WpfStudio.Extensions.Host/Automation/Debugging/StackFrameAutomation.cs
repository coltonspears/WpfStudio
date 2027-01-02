using System.IO;
using EnvDTE;
using WpfStudio.Extensibility.Ide.Debugging;
using Thread = EnvDTE.Thread;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// A call of the paused thread.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="frame">The call.</param>
/// <param name="depth">Its place in the stack, from 0.</param>
internal sealed class StackFrameAutomation(IAutomation automation, IdeFrame frame, int depth) : AutomationObject(automation)
{
    private readonly Lazy<Expressions> _locals = new(() => ExpressionAutomation.CreateAll(
        automation,
        UiWait.For(() => automation.Ide.Debugger.ReadLocalsAsync(depth))));

    public Thread? Parent => DTE.Debugger.CurrentThread;

    public string FunctionName => frame.Function;

    public string FileName => frame.Path ?? "";

    public uint LineNumber => (uint)frame.Line;

    public uint Depth => (uint)depth;

    public bool UserCode => frame.Path is not null;

    public string Language => Path.GetExtension(frame.Path)?.ToUpperInvariant() switch
    {
        ".CS" or ".XAML" => "C#",
        ".VB"            => "Basic",
        _                => ""
    };

    public Expressions Locals => _locals.Value;
}
