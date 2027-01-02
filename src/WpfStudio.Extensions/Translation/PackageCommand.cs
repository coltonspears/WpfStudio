using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Translation;

/// <summary>
/// A command of an extension's package, as its command table describes it.
/// </summary>
/// <param name="Package">The package that runs it.</param>
/// <param name="Button">The command's entry in the table.</param>
/// <param name="ShownIn">The states of the IDE in which it shows before its package has loaded. Empty means always.</param>
public sealed record PackageCommand(Guid Package, CommandButton Button, IReadOnlyList<Guid> ShownIn);
