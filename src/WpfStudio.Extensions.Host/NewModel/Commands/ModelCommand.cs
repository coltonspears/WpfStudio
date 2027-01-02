using Microsoft.VisualStudio.Extensibility.Commands;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.NewModel.Commands;

/// <summary>
/// A command of an extension and what stands for it in the window.
/// </summary>
/// <param name="Command">The extension's object.</param>
/// <param name="Contributed">The command in the window.</param>
/// <param name="Handler">Runs it.</param>
internal sealed record ModelCommand(Command Command, ContributedCommand Contributed, ModelCommandHandler Handler);
