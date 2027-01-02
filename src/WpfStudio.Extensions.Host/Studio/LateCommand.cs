using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// A command whose object is only made when a menu shows it or somebody runs it.
/// </summary>
/// <param name="make">Makes the object.</param>
internal sealed class LateCommand(Func<ICommandHandler> make) : ICommandHandler
{
    private readonly Lazy<ICommandHandler> _handler = new(make);

    /// <inheritdoc/>
    public void Refresh(ContributedCommand command) => _handler.Value.Refresh(command);

    /// <inheritdoc/>
    public Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default) =>
        _handler.Value.RunAsync(command, argument, cancellationToken);
}
