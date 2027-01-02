using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Settings;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Tests.Contributions;

/// <summary>
/// Handlers that note what ran instead of loading an extension.
/// </summary>
internal sealed class RecordingHandlers : IExtensionHandlers
{
    public List<string> Ran { get; } = [];

    public List<PackageCommand> Commands { get; } = [];

    public Action<ContributedCommand> OnRefresh { get; set; } = _ => { };

    public ICommandHandler ForCommand(PackageCommand command)
    {
        Commands.Add(command);
        return new CommandHandler(this);
    }

    public IPaneHandler ForPane(ToolWindowRegistration toolWindow) => new PaneHandler();

    public IOptionsPageHandler ForOptionsPage(OptionsPageRegistration page) => new OptionsPageHandler();

    public IOptionsPageHandler ForSettings(DeclaredCategory category) => new OptionsPageHandler();

    private sealed class CommandHandler : ICommandHandler
    {
        private readonly RecordingHandlers _owner;

        public CommandHandler(RecordingHandlers owner)
        {
            _owner = owner;
        }

        public void Refresh(ContributedCommand command) => _owner.OnRefresh(command);

        public Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default)
        {
            _owner.Ran.Add(command.Title);
            return Task.CompletedTask;
        }
    }

    private sealed class PaneHandler : IPaneHandler
    {
        public Task<object> CreateAsync(ContributedPane pane, CancellationToken cancellationToken = default) => Task.FromResult<object>(pane.Title);
    }

    private sealed class OptionsPageHandler : IOptionsPageHandler
    {
        public Task<object> OpenAsync(CancellationToken cancellationToken = default) => Task.FromResult<object>("page");

        public Task<bool> ApplyAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task CancelAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
