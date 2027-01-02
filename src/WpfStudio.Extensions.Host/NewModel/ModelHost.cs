using System.Windows.Threading;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.UI;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// Runs the extensions of Visual Studio's newer model. There they run in a process of their own. Here they run beside WpfStudio, in
/// the background, because Visual Studio's way of talking to that process isn't documented.
/// </summary>
internal sealed class ModelHost : IExtensionListener
{
    private readonly ModelParts _parts;
    private readonly IStartRecord _record;
    private readonly VisualStudioExtensibility _extensibility;
    private readonly List<ModelPackage> _packages = [];
    private bool _hasBegun;

    /// <summary>
    /// Waits for extensions.
    /// </summary>
    /// <param name="parts">What the extensions are made of.</param>
    /// <param name="record">Remembers which extensions are starting.</param>
    public ModelHost(ModelParts parts, IStartRecord record)
    {
        _parts = parts;
        _record = record;
        _extensibility = new VisualStudioExtensibility(parts.Services);
        AsyncCommand.Start = (command, parameter) => _ = RunAsync(command, parameter);
    }

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, ExtensionLoadContext context)
    {
        if (extension.ModelLibraries.Count == 0)
        {
            return;
        }

        var added = new ModelPackage(extension, context, _parts);
        _packages.Add(added);
        if (_hasBegun)
        {
            _ = StartAsync(added);
        }
    }

    /// <inheritdoc/>
    public void Begin()
    {
        _hasBegun = true;
        foreach (var package in _packages)
        {
            _ = StartAsync(package);
        }
    }

    /// <inheritdoc/>
    public void Stop()
    {
        foreach (var package in _packages)
        {
            try
            {
                package.Dispose();
            }
            catch (Exception error)
            {
                // The window closes either way, and the other extensions must still be told.
                _parts.Troubles.Tell(package.Name, error);
            }
        }

        _packages.Clear();
    }

    private async Task StartAsync(ModelPackage package)
    {
        // The window comes first, as with packages.
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        _record.Begin(package.Id);
        try
        {
            await package.StartAsync();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _parts.Troubles.Tell(package.Name, error);
        }
        finally
        {
            _record.End(package.Id);
        }
    }

    // A button in what an extension shows runs its command in the background, as a menu does.
    private async Task RunAsync(AsyncCommand command, object? parameter)
    {
        var context = _parts.Contexts.Take(_extensibility);
        try
        {
            await Task.Run(() => command.ExecuteAsync(parameter, context, CancellationToken.None));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _parts.Troubles.Tell(Owners.Of(error) ?? "Extension", error);
        }
    }
}
