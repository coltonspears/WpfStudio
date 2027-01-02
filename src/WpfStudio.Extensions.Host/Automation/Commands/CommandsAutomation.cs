using System.ComponentModel.Design;
using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Commands;

/// <summary>
/// The commands in the automation model: those of extensions, and WpfStudio's own by their names in Visual Studio.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class CommandsAutomation(IAutomation automation) : AutomationList<Command>(automation)
{
    public DTE Parent => DTE;

    /// <inheritdoc/>
    protected override IReadOnlyList<Command> Items => [.. Automation.Commands.Contributed.Select(command => Of(command.CanonicalName.Length > 0 ? command.CanonicalName : command.Id, command.Id))];

    public Command Item(object index, int ID = 0)
    {
        if (index is string name && !Guid.TryParse(name, out _) && Automation.Commands.Knows(name))
        {
            return Of(name, Automation.Commands.IdOf(name));
        }

        var wanted = $"{index}:{ID}";

        return index is string ? Items.FirstOrDefault(command => wanted.Equals($"{command.Guid}:{command.ID}", StringComparison.OrdinalIgnoreCase)) ?? Item(index) : Item(index);
    }

    public void Raise(string Guid, int ID, ref object? CustomIn, ref object? CustomOut) =>
        Automation.Commands.Run(new CommandID(new Guid(Guid), ID), CustomIn as string);

    /// <inheritdoc/>
    protected override bool IsNamed(Command item, string name) => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    private Command Of(string name, string id) => PartialObject.Of<Command>(new CommandAutomation(Automation, name, id));
}
