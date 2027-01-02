using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the events of the window as a whole.
/// </summary>
internal sealed class DteHappenings : ObservableRecipient, DTEEvents, IRecipient<IdeStateChangedMessage>
{
    private bool _isDebugging;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="messenger">Tells of the window.</param>
    public DteHappenings(IMessenger messenger)
        : base(messenger)
    {
        VsShellUtilities.ShutdownToken.Register(() => OnBeginShutdown?.Invoke());
        IsActive = true;
    }

    /// <inheritdoc/>
    public event _dispDTEEvents_OnStartupCompleteEventHandler? OnStartupComplete
    {
        // Extensions run only once the window is up, so this has always happened already.
        add => value?.Invoke();
        remove { }
    }

    /// <inheritdoc/>
    public event _dispDTEEvents_OnBeginShutdownEventHandler? OnBeginShutdown;

    /// <inheritdoc/>
    public event _dispDTEEvents_ModeChangedEventHandler? ModeChanged;

    /// <inheritdoc/>
    public event _dispDTEEvents_OnMacrosRuntimeResetEventHandler? OnMacrosRuntimeReset
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public void Receive(IdeStateChangedMessage message)
    {
        if (_isDebugging == message.State.IsDebugging)
        {
            return;
        }

        _isDebugging = message.State.IsDebugging;
        ModeChanged?.Invoke(_isDebugging ? vsIDEMode.vsIDEModeDesign : vsIDEMode.vsIDEModeDebug);
    }
}
