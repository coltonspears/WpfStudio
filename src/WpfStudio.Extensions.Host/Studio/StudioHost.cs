using System.Windows.Threading;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// Runs the extensions that are made for WpfStudio.
/// </summary>
/// <param name="parts">What they are connected to.</param>
/// <param name="record">Remembers which extensions are starting.</param>
internal sealed class StudioHost(StudioParts parts, IStartRecord record) : IExtensionListener
{
    private readonly List<StudioExtension> _extensions = [];
    private bool _hasBegun;

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, ExtensionLoadContext context)
    {
        if (extension.StudioLibraries.Count == 0)
        {
            return;
        }

        var added = new StudioExtension(extension, context, parts);
        _extensions.Add(added);
        if (_hasBegun)
        {
            _ = StartAsync(added);
        }
    }

    /// <inheritdoc/>
    public void Begin()
    {
        _hasBegun = true;
        foreach (var extension in _extensions)
        {
            _ = StartAsync(extension);
        }
    }

    /// <inheritdoc/>
    public void Stop()
    {
        foreach (var extension in _extensions)
        {
            try
            {
                UiWait.For(() => extension.DisposeAsync().AsTask());
            }
            catch (Exception error)
            {
                // The window closes either way, and the other extensions must still be told.
                parts.Troubles.Tell(extension.Name, error);
            }
        }

        _extensions.Clear();
    }

    private async Task StartAsync(StudioExtension extension)
    {
        // The window comes first, as with packages.
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        record.Begin(extension.Id);
        try
        {
            await extension.StartAsync();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            parts.Troubles.Tell(extension.Name, error);
        }
        finally
        {
            record.End(extension.Id);
        }
    }
}
