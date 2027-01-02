using System.Collections;
using Microsoft.VisualStudio.CommandBars;

namespace WpfStudio.Extensions.Host.Automation.Commands;

/// <summary>
/// The menus and toolbars that old extensions change by hand. WpfStudio's can't be changed this way, so there are none:
/// an extension that looks for one by name is told that it doesn't exist, and keeps the menus of its own command table.
/// </summary>
internal sealed class CommandBarsAutomation
{
    public int Count => 0;

    public CommandBar this[object Index] => throw new ArgumentException($"There is no command bar \"{Index}\" in WpfStudio.", nameof(Index));

    public IEnumerator GetEnumerator() => ((CommandBar[])[]).GetEnumerator();
}
