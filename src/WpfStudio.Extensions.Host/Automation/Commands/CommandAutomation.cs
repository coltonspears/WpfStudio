using System.Globalization;
using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Commands;

/// <summary>
/// A command in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="name">Its name, such as Edit.FormatDocument.</param>
/// <param name="id">Its group and number, with a colon between them. Empty for a command that has none here.</param>
internal sealed class CommandAutomation(IAutomation automation, string name, string id) : AutomationObject(automation)
{
    public string Name => name;

    public string LocalizedName => name;

    public EnvDTE.Commands Collection => DTE.Commands;

    public string Guid => id.Contains(':', StringComparison.Ordinal) ? $"{{{id[..id.IndexOf(':', StringComparison.Ordinal)].ToUpperInvariant()}}}" : "";

    public int ID => int.TryParse(id[(id.LastIndexOf(':') + 1)..], CultureInfo.InvariantCulture, out var number) ? number : 0;

    public bool IsAvailable => Automation.Commands.CanRun(name);

    public object Bindings => Automation.Commands
        .ShortcutsOf(name)
        .Select(shortcut => $"Global::{shortcut}")
        .ToArray<object>();
}
