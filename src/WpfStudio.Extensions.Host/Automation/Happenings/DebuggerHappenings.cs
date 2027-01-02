using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Automation.Debugging;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the events of the debugger.
/// </summary>
internal sealed class DebuggerHappenings : ObservableRecipient, DebuggerEvents, IRecipient<IdeStateChangedMessage>
{
    private IdeState _last = new();

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="messenger">Tells of the debugger.</param>
    public DebuggerHappenings(IMessenger messenger)
        : base(messenger)
    {
        IsActive = true;
    }

    /// <inheritdoc/>
    public event _dispDebuggerEvents_OnEnterRunModeEventHandler? OnEnterRunMode;

    /// <inheritdoc/>
    public event _dispDebuggerEvents_OnEnterDesignModeEventHandler? OnEnterDesignMode;

    /// <inheritdoc/>
    public event _dispDebuggerEvents_OnEnterBreakModeEventHandler? OnEnterBreakMode;

    /// <inheritdoc/>
    public event _dispDebuggerEvents_OnContextChangedEventHandler? OnContextChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public void Receive(IdeStateChangedMessage message)
    {
        var (before, now) = (_last, message.State);
        _last = now;
        if (before.IsDebugging == now.IsDebugging && before.Pause == now.Pause)
        {
            return;
        }

        switch (now)
        {
            case { IsDebugging: false }:
                OnEnterDesignMode?.Invoke(dbgEventReason.dbgEventReasonStopDebugging);

                break;
            case { Pause: null }:
                OnEnterRunMode?.Invoke(before.IsDebugging ? dbgEventReason.dbgEventReasonGo : dbgEventReason.dbgEventReasonLaunchProgram);

                break;
            default:
                // What handlers want to happen next isn't done: the user decides that.
                OnEnterBreakMode?.Invoke(Reasons.Of(now.Pause), out _);

                break;
        }
    }
}
