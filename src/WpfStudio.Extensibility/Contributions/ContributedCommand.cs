using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// A command that was added to the IDE: by an extension, or later by a feature of WpfStudio itself.
/// </summary>
public sealed partial class ContributedCommand : ObservableObject
{
    private readonly ICommandHandler _handler;

    /// <summary>
    /// Creates a command.
    /// </summary>
    public ContributedCommand(string id, string owner, ICommandHandler handler)
    {
        Id = id;
        Owner = owner;
        _handler = handler;
    }

    /// <summary>
    /// What identifies the command, also in the keymap.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// The name of the extension it belongs to.
    /// </summary>
    public string Owner { get; }

    /// <summary>
    /// Its text in a menu.
    /// </summary>
    [ObservableProperty]
    public partial string Title { get; set; } = "";

    /// <summary>
    /// A longer explanation, shown as a tooltip.
    /// </summary>
    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    /// <summary>
    /// Whether menus show it.
    /// </summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    /// <summary>
    /// Whether it can run now.
    /// </summary>
    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Whether menus show a tick beside it.
    /// </summary>
    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    /// <summary>
    /// Its picture, or null.
    /// </summary>
    public ContributedIcon? Icon { get; init; }

    /// <summary>
    /// Whether the command palette lists it.
    /// </summary>
    public bool IsInPalette { get; init; } = true;

    /// <summary>
    /// The shortcuts it starts out with, such as "Ctrl+K, Ctrl+D".
    /// </summary>
    public IReadOnlyList<string> Shortcuts { get; init; } = [];

    /// <summary>
    /// The name others use to run it, such as "Tools.DoSomething", or empty.
    /// </summary>
    public string CanonicalName { get; init; } = "";

    /// <summary>
    /// Brings the text and the state up to date.
    /// </summary>
    public void Refresh() => _handler.Refresh(this);

    /// <summary>
    /// Runs the command.
    /// </summary>
    public Task RunAsync(string? argument = null, CancellationToken cancellationToken = default) =>
        _handler.RunAsync(this, argument, cancellationToken);

    /// <summary>
    /// The commands to show in this one's place: its entries when it stands for a list, otherwise itself.
    /// </summary>
    public IReadOnlyList<ContributedCommand> Expand() => _handler is IListCommandHandler list ? list.Expand(this) : [this];
}
