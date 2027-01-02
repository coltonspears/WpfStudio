using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// Where extensions say that several changes belong together. WpfStudio notes it, but undoes each change by itself.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class UndoAutomation(IAutomation automation) : AutomationObject(automation)
{
    public DTE Parent => DTE;

    public bool IsOpen { get; private set; }

    public bool IsStrict { get; private set; }

    public bool IsAborted { get; private set; }

    public void Open(string Name, bool Strict = false)
    {
        IsOpen = true;
        IsStrict = Strict;
        IsAborted = false;
    }

    public void Close() => IsOpen = false;

    public void SetAborted()
    {
        IsAborted = true;
        IsOpen = false;
    }
}
