using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Debugging;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Tells extensions what the debugger does. Its members are those of <see cref="IVsDebugger"/> that work.
/// </summary>
internal sealed class DebuggerService : ObservableRecipient, IRecipient<IdeStateChangedMessage>
{
    private readonly IIdeDebugger _debugger;
    private readonly ITroubles _troubles;
    private readonly Registrations<IVsDebuggerEvents> _listeners = new();
    private DBGMODE _mode;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="debugger">The debugger.</param>
    /// <param name="troubles">Told of extensions that fail.</param>
    /// <param name="messenger">Tells when the debugger does something else.</param>
    public DebuggerService(IIdeDebugger debugger, ITroubles troubles, IMessenger messenger)
        : base(messenger)
    {
        _debugger = debugger;
        _troubles = troubles;
        Interface = PartialObject.Of<IVsDebugger>(this);
        IsActive = true;
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public IVsDebugger Interface { get; }

    /// <inheritdoc/>
    public void Receive(IdeStateChangedMessage message)
    {
        var mode = ModeOf(message.State);
        if (mode == _mode)
        {
            return;
        }

        _mode = mode;
        foreach (var listener in _listeners.Items)
        {
            try
            {
                listener.OnModeChange(mode);
            }
            catch (Exception error)
            {
                _troubles.Tell(listener, error);
            }
        }
    }

    public int AdviseDebuggerEvents(IVsDebuggerEvents pSink, out uint pdwCookie) => _listeners.Add(pSink, out pdwCookie);

    public int UnadviseDebuggerEvents(uint dwCookie) => _listeners.Remove(dwCookie);

    public int GetMode(DBGMODE[] pdbgmode)
    {
        if (pdbgmode is not { Length: > 0 })
        {
            return VSConstants.E_INVALIDARG;
        }

        pdbgmode[0] = _mode;

        return VSConstants.S_OK;
    }

    public int GetDataTipValue(IVsTextLines pTextBuf, TextSpan[] pTS, string? pszExpression, out string? pbstrValue)
    {
        pbstrValue = string.IsNullOrEmpty(pszExpression) ? null : UiWait.For(() => _debugger.EvaluateAsync(pszExpression))?.Value;

        return pbstrValue is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    private static DBGMODE ModeOf(IdeState state) => state switch
    {
        { IsDebugging: false } => DBGMODE.DBGMODE_Design,
        { Pause: not null }    => DBGMODE.DBGMODE_Break,
        _                      => DBGMODE.DBGMODE_Run
    };
}
