using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;
using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Extensibility.LanguageServer;
using Microsoft.VisualStudio.Extensibility.ToolWindows;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Host.NewModel.Commands;
using WpfStudio.Extensions.Host.NewModel.Editors;
using WpfStudio.Extensions.Host.NewModel.Windows;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// An extension of the newer model.
/// </summary>
/// <param name="name">The name of its package.</param>
/// <param name="context">Loads its libraries.</param>
/// <param name="types">What it adds.</param>
/// <param name="parts">What it needs of WpfStudio.</param>
internal sealed class ModelExtension(string name, ExtensionLoadContext context, ModelTypes types, ModelParts parts) : IDisposable
{
    private readonly ModelTexts _texts = new(context.Id, context.Folders[0]);
    private readonly ModelIcons _icons = new(context.Folders[0]);
    private readonly SerialWork _work = new(name, parts.Troubles);
    private readonly ModelOffers _offers = new(parts.Container, parts.Promises);
    private readonly VisualStudioExtensibility _extensibility = new(parts.Services);
    private readonly TaskCompletionSource _wanted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<IDisposable> _held = [];
    private ExtensionCore? _extension;

    /// <summary>
    /// Tells the other extensions which services it will have. Whoever asks for one starts it.
    /// </summary>
    public void Announce() => _offers.Promise(types.Services, () => _wanted.TrySetResult());

    /// <summary>
    /// Starts it as soon as it wants to be.
    /// </summary>
    /// <returns>Ends when it runs, or when it waits for something to happen.</returns>
    public async Task StartAsync()
    {
        try
        {
            _extension = types.Extension is { } type ? (ExtensionCore?)Activator.CreateInstance(type) ?? new PlainExtension() : new PlainExtension();
            var condition = _extension.ExtensionConfiguration?.LoadedWhen;
            if (condition is null || parts.Conditions.IsMetAtStart(condition))
            {
                _wanted.TrySetResult();
            }
            else
            {
                parts.Conditions.Follow(condition, isMet => _ = isMet && _wanted.TrySetResult());
            }

            var running = RunAsync(_extension);
            if (_wanted.Task.IsCompleted)
            {
                await running;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _offers.Settle();
            parts.Troubles.Tell(name, error);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _offers.Dispose();
        for (var at = _held.Count - 1; at >= 0; at--)
        {
            _held[at].Dispose();
        }

        _held.Clear();
        _extension?.Dispose();
    }

    private async Task RunAsync(ExtensionCore extension)
    {
        await _wanted.Task;
        try
        {
            await FillAsync(extension, Open(extension));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            parts.Troubles.Tell(name, error);
        }
    }

    private ModelActivator Open(ExtensionCore extension)
    {
        try
        {
            var activator = new ModelActivator(extension, _extensibility, name);
            _held.Add(activator);
            _offers.Offer(activator);

            return activator;
        }
        finally
        {
            _offers.Settle();
        }
    }

    private async Task FillAsync(ExtensionCore extension, ModelActivator activator)
    {
        await Task.Run(() => extension.StartAsync(_extensibility, extension.ShutdownToken));
        var described = types.Properties
            .Select(property => TryGet(() => property.GetValue(null)))
            .OfType<object>()
            .ToList();

        // A service is made for whoever asks for it.
        var services = activator.Offered
            .Select(service => service.Configuration)
            .Concat(described.OfType<BrokeredServiceConfiguration>())
            .Select(service => service.ImplementationType)
            .ToHashSet();
        var made = await Task.Run(() => types.Classes
            .Where(type => !services.Contains(type))
            .Select(type => TryGet(() => activator.Make(type)))
            .OfType<object>()
            .ToList());
        parts.Kinds.Add(described.OfType<DocumentTypeConfiguration>());
        _held.AddRange(made.OfType<IDisposable>());

        var commands = made.OfType<Command>().Select(Connect).ToList();
        var windows = made
            .OfType<ToolWindow>()
            .Select(window => new ModelPane(window, _texts, parts, _work))
            .ToList();
        parts.ToolWindows.Add(windows);
        var menus = new ModelMenus(context.Id, name, _texts, commands);
        menus.Add(described, [.. windows.Select(window => window.Configuration.Toolbar?.Toolbar).OfType<ToolbarConfiguration>()]);
        _held.Add(parts.Registry.Add(new ContributionSet
        {
            Commands = [.. commands.Select(command => command.Contributed)],
            Placements = menus.Placements,
            Panes = [.. windows.Select(window => window.Describe(name))]
        }));
        foreach (var window in windows)
        {
            window.Begin();
        }

        await Task.WhenAll(commands.Select(command => command.Handler.PrepareAsync()).Concat(made.OfType<ExtensionPart>().Select(PrepareAsync)));
        Connect(made);
    }

    private ModelCommand Connect(Command command)
    {
        var configuration = command.CommandConfiguration;
        var handler = new ModelCommandHandler(command, _texts, parts.Conditions, () => parts.Contexts.Take(_extensibility));
        var contributed = new ContributedCommand($"{context.Id}:{command.GetType().FullName}", name, handler)
        {
            Icon = _icons.Of(configuration.Icon?.Icon),
            Shortcuts = [.. (configuration.Shortcuts ?? []).Select(ModelShortcuts.Of).OfType<string>()],
            CanonicalName = command.GetType().FullName ?? ""
        };
        handler.Follow(contributed);

        return new ModelCommand(command, contributed, handler);
    }

    private void Connect(List<object> made)
    {
        foreach (var provider in made.OfType<LanguageServerProvider>())
        {
            parts.Servers.Add(new ModelServer(provider, context.Id, _texts, parts.Kinds, parts.Files));
        }

        parts.Editors.Add([.. made.OfType<ITextViewExtension>()], _extensibility, _work);
    }

    private Task PrepareAsync(ExtensionPart part) => _work.AddAsync(() => part.StartAsync(_extension?.ShutdownToken ?? CancellationToken.None));

    // One class that fails must not keep the others from working.
    private T? TryGet<T>(Func<T> get)
        where T : class?
    {
        try
        {
            return get();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            parts.Troubles.Tell(name, error);

            return null;
        }
    }
}
