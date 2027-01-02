using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// Processes of this computer.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="find">Tells which they are now.</param>
internal sealed class ProcessesAutomation(IAutomation automation, Func<IEnumerable<System.Diagnostics.Process>> find) : AutomationList<Process>(automation)
{
    public EnvDTE.Debugger Parent => DTE.Debugger;

    /// <inheritdoc/>
    protected override IReadOnlyList<Process> Items =>
    [
        .. find().Select(process => PartialObject.Of<EnvDTE80.Process2>(new ProcessAutomation(Automation, process)))
    ];

    /// <inheritdoc/>
    protected override bool IsNamed(Process item, string name) => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
}
