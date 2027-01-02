using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide.Building;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// Builds for extensions.
/// </summary>
public sealed class IdeBuild : ObservableRecipient, IIdeBuild, IRecipient<BuildStartedMessage>, IRecipient<BuildEndedMessage>
{
    private readonly ShellViewModel _shell;
    private BuildResultKind? _last;
    private CancellationTokenSource? _stop;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="shell">The window.</param>
    /// <param name="messenger">Tells when builds start and end.</param>
    public IdeBuild(ShellViewModel shell, IMessenger messenger)
        : base(messenger)
    {
        _shell = shell;
        IsActive = true;
    }

    /// <inheritdoc/>
    public bool IsBuilding { get; private set; }

    /// <inheritdoc/>
    public void Receive(BuildStartedMessage message)
    {
        IsBuilding = true;
        _last = null;
    }

    /// <inheritdoc/>
    public void Receive(BuildEndedMessage message)
    {
        IsBuilding = false;
        _last = message.Result;
    }

    /// <inheritdoc/>
    public async Task<bool> RunAsync(BuildAction action, string? project = null)
    {
        using var stop = new CancellationTokenSource();
        _stop = stop;
        _last = null;
        try
        {
            await _shell.BuildAndLaunch.RunBuildAsync(OperationOf(action), stop.Token, project);
        }
        finally
        {
            _stop = null;
        }

        // Nothing has ended when something else kept the build from starting.
        return _last == BuildResultKind.Succeeded;
    }

    /// <inheritdoc/>
    public void Cancel()
    {
        _stop?.Cancel();
        _shell.BuildCancelCommand.Execute(null);
        _shell.RebuildCancelCommand.Execute(null);
        _shell.CleanCancelCommand.Execute(null);
    }

    private static BuildOperation OperationOf(BuildAction action) => action switch
    {
        BuildAction.Rebuild => BuildOperation.Rebuild,
        BuildAction.Clean   => BuildOperation.Clean,
        _                   => BuildOperation.Build
    };
}
