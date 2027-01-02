using System.ComponentModel.Design;
using Microsoft.VisualStudio.OLE.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// What an extension hands over with a menu that it opens: it answers for the menu's commands before the extension's package does.
/// </summary>
public sealed class MenuTarget
{
    private IOleCommandTarget? _target;

    /// <summary>
    /// Lets a target answer for as long as its menu is open.
    /// </summary>
    /// <param name="target">The target, or null when the menu came without one.</param>
    /// <param name="show">Opens the menu, and returns when it has closed.</param>
    /// <returns>What <paramref name="show"/> returns.</returns>
    public T During<T>(IOleCommandTarget? target, Func<T> show)
    {
        var before = _target;
        _target = target;
        try
        {
            return show();
        }
        finally
        {
            _target = before;
        }
    }

    /// <summary>
    /// Finds who runs a command of the open menu.
    /// </summary>
    /// <param name="button">The command.</param>
    /// <param name="number">Which entry is meant when the command stands for a whole list.</param>
    /// <returns>Null when no menu is open, or when its target doesn't know the command.</returns>
    internal ICommandHandler? Find(CommandButton button, int number = 0)
    {
        if (_target is null)
        {
            return null;
        }

        var handler = new TargetCommandHandler(_target, new CommandID(button.Key.Set, button.Key.Id + number), button.Flags);

        return handler.IsKnown ? handler : null;
    }
}
