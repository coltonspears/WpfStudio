using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// A named value of an object.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="parent">The list it is in.</param>
/// <param name="name">Its name.</param>
/// <param name="read">Reads it.</param>
/// <param name="write">Changes it.</param>
internal sealed class PropertyAutomation(IAutomation automation, Properties parent, string name, Func<object?> read, Action<object?> write) : AutomationObject(automation)
{
    public object? Value
    {
        get => read();
        set => write(value);
    }

    public string Name => name;

    public short NumIndices => 0;

    public object Application => DTE;

    public Properties Parent => parent;

    public Properties Collection => parent;
}
