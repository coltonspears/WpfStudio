using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.Extensibility;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// An extension that is made for WpfStudio.
/// </summary>
/// <param name="index">What it contains.</param>
/// <param name="context">Loads its libraries.</param>
/// <param name="parts">What it is connected to.</param>
internal sealed class StudioExtension(ExtensionIndex index, ExtensionLoadContext context, StudioParts parts) : IAsyncDisposable
{
    private readonly CancellationTokenSource _ending = new();
    private readonly List<IDisposable> _held = [];
    private ServiceProvider? _services;
    private bool _hasEntries;

    /// <summary>
    /// Its id.
    /// </summary>
    public string Id => context.Id;

    /// <summary>
    /// Its name.
    /// </summary>
    public string Name => index.Manifest.DisplayName;

    /// <summary>
    /// Loads it and adds to the window what it has.
    /// </summary>
    public async Task StartAsync()
    {
        var classes = await Task.Run(() => index.StudioLibraries.SelectMany(library => ClassesOf(library)).ToList());
        if (classes.Count == 0)
        {
            throw new InvalidOperationException($"{string.Join(", ", index.StudioLibraries)} has no public class that implements {nameof(IStudioExtension)}.");
        }

        var builder = new StudioBuilder(Id, Name, context.Folders[0], parts);
        parts.Window.AddTo(builder.Services);
        foreach (var type in classes)
        {
            ((IStudioExtension?)Activator.CreateInstance(type))?.Configure(builder);
        }

        _services = builder.Services.BuildServiceProvider();
        _held.Add(parts.Registry.Add(builder.Build(_services)));
        foreach (var type in builder.Parts)
        {
            Connect(type, _services);
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _ending.CancelAsync();
        foreach (var held in _held)
        {
            held.Dispose();
        }

        _held.Clear();
        if (_hasEntries)
        {
            parts.Messenger.Send(new ExplorerEntriesChangedMessage());
        }

        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        _ending.Dispose();
    }

    private List<Type> ClassesOf(string library) =>
    [
        .. context
            .LoadOwn(library)
            .ExportedTypes
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(typeof(IStudioExtension)))
    ];

    // One part that fails must not keep the others from working.
    private void Connect(Type type, ServiceProvider services)
    {
        try
        {
            var part = services.GetRequiredService(type);
            _held.Add(parts.Helpers.Add(part));
            if (part is IExplorerEntries)
            {
                _hasEntries = true;
                parts.Messenger.Send(new ExplorerEntriesChangedMessage());
            }

            foreach (var tool in AgentMethods.Of(part))
            {
                if (parts.Window.AgentTools is { } tools)
                {
                    _held.Add(tools.Add(tool));
                }
            }

            if (part is IStudioStart start)
            {
                _ = RunAsync(start);
            }
        }
        catch (Exception error)
        {
            parts.Troubles.Tell(Name, error);
        }
    }

    private async Task RunAsync(IStudioStart start)
    {
        try
        {
            await start.StartAsync(_ending.Token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            parts.Troubles.Tell(Name, error);
        }
    }
}
