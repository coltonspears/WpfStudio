namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// A collection that was read while the program was paused, and doesn't change.
/// </summary>
/// <typeparam name="T">What it holds.</typeparam>
/// <param name="automation">The model.</param>
/// <param name="items">What it holds.</param>
/// <param name="nameOf">The name of each.</param>
internal sealed class FixedList<T>(IAutomation automation, IReadOnlyList<T> items, Func<T, string> nameOf) : AutomationList<T>(automation)
    where T : class
{
    public EnvDTE.Debugger Parent => DTE.Debugger;

    /// <inheritdoc/>
    protected override IReadOnlyList<T> Items => items;

    /// <inheritdoc/>
    protected override bool IsNamed(T item, string name) => nameOf(item) == name;
}
