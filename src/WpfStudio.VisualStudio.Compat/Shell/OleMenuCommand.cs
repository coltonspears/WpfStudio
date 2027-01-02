using System.ComponentModel.Design;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A command whose text, state and picture can change.
/// </summary>
public class OleMenuCommand : MenuCommand
{
    private string _text;

    public OleMenuCommand(EventHandler invokeHandler, CommandID id)
        : this(invokeHandler, null, null, id, string.Empty)
    {
    }

    public OleMenuCommand(EventHandler invokeHandler, CommandID id, string text)
        : this(invokeHandler, null, null, id, text)
    {
    }

    public OleMenuCommand(EventHandler invokeHandler, EventHandler changeHandler, CommandID id)
        : this(invokeHandler, changeHandler, null, id, string.Empty)
    {
    }

    public OleMenuCommand(EventHandler invokeHandler, EventHandler changeHandler, CommandID id, string text)
        : this(invokeHandler, changeHandler, null, id, text)
    {
    }

    public OleMenuCommand(EventHandler invokeHandler, EventHandler changeHandler, EventHandler beforeQueryStatus, CommandID id)
        : this(invokeHandler, changeHandler, beforeQueryStatus, id, string.Empty)
    {
    }

    public OleMenuCommand(EventHandler invokeHandler, EventHandler changeHandler, EventHandler beforeQueryStatus, CommandID id, string text)
        : base(invokeHandler, id)
    {
        _text = text;
        Handler = invokeHandler;
        if (changeHandler is not null)
        {
            CommandChanged += changeHandler;
        }

        if (beforeQueryStatus is not null)
        {
            BeforeQueryStatus += beforeQueryStatus;
        }
    }

    public event EventHandler BeforeQueryStatus;

    public virtual string Text
    {
        get
        {
            BeforeQueryStatus?.Invoke(this, EventArgs.Empty);
            return _text;
        }
        set
        {
            if (_text != value)
            {
                _text = value;
                OnCommandChanged(EventArgs.Empty);
            }
        }
    }

    public string ParametersDescription { get; set; }

    public int MatchedCommandId { get; set; }

    internal string CurrentText => _text;

    private EventHandler Handler { get; }

    public virtual bool DynamicItemMatch(int cmdId)
    {
        return false;
    }

    public override void Invoke(object inArg)
    {
        Handler?.Invoke(this, new OleMenuCmdEventArgs(inArg, IntPtr.Zero));
    }

    public virtual void Invoke(object inArg, IntPtr outArg)
    {
        Invoke(inArg, outArg, OLE.Interop.OLECMDEXECOPT.OLECMDEXECOPT_DODEFAULT);
    }

    public virtual void Invoke(object inArg, IntPtr outArg, OLE.Interop.OLECMDEXECOPT options)
    {
        Handler?.Invoke(this, new OleMenuCmdEventArgs(inArg, outArg, options));
    }

    public override void Invoke()
    {
        Invoke(null);
    }

    internal void Query()
    {
        BeforeQueryStatus?.Invoke(this, EventArgs.Empty);
    }
}
