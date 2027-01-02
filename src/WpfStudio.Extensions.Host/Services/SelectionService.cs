using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Tells extensions what is selected, which document is active, and which states of the window hold.
/// </summary>
internal sealed class SelectionService : ObservableRecipient, IVsMonitorSelection, IRecipient<IdeStateChangedMessage>, IRecipient<DocumentChangedMessage>
{
    private readonly IIdeWorkspace _workspace;
    private readonly IOpenProjects _projects;
    private readonly IRunningDocuments _running;
    private readonly Registrations<IVsSelectionEvents> _listeners = new();
    private readonly List<Guid> _contexts = [Guid.Empty];
    private ItemPlace _selected;
    private DocumentFrame? _active;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="workspace">The selection in the Solution Explorer.</param>
    /// <param name="projects">The projects.</param>
    /// <param name="running">The open files.</param>
    /// <param name="messenger">Tells what changes.</param>
    public SelectionService(IIdeWorkspace workspace, IOpenProjects projects, IRunningDocuments running, IMessenger messenger)
        : base(messenger)
    {
        _workspace = workspace;
        _projects = projects;
        _running = running;
        _selected = Selected;
        _active = running.Active?.Frame;
        IsActive = true;
    }

    // While the user edits a file, it is the file that counts as selected, as in Visual Studio.
    private ItemPlace Selected => _projects.PlaceOf(_workspace.SelectedPath ?? _running.Active?.Document.Path);

    /// <inheritdoc/>
    public void Receive(IdeStateChangedMessage message) => TellSelection();

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        if (message.Change is not (DocumentChange.Activated or DocumentChange.Closed))
        {
            return;
        }

        var before = _active;
        _active = _running.Active?.Frame;
        if (!ReferenceEquals(before, _active))
        {
            TellElement(VSConstants.VSSELELEMID.SEID_DocumentFrame, before, _active);
            TellElement(VSConstants.VSSELELEMID.SEID_WindowFrame, before, _active);
        }

        TellSelection();
    }

    /// <inheritdoc/>
    public int GetCurrentSelection(out nint ppHier, out uint pitemid, out IVsMultiItemSelect? ppMIS, out nint ppSC)
    {
        var selected = Selected;
        ppHier = selected.Project is null ? 0 : Marshal.GetIUnknownForObject(selected.Project);
        pitemid = selected.Item;
        ppMIS = null;
        ppSC = 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int AdviseSelectionEvents(IVsSelectionEvents pSink, out uint pdwCookie) => _listeners.Add(pSink, out pdwCookie);

    /// <inheritdoc/>
    public int UnadviseSelectionEvents(uint dwCookie) => _listeners.Remove(dwCookie);

    /// <inheritdoc/>
    public int GetCurrentElementValue(uint elementid, out object? pvarValue)
    {
        pvarValue = (VSConstants.VSSELELEMID)elementid switch
        {
            VSConstants.VSSELELEMID.SEID_DocumentFrame  => _running.Active?.Frame,
            VSConstants.VSSELELEMID.SEID_WindowFrame    => _running.Active?.Frame,
            VSConstants.VSSELELEMID.SEID_StartupProject => _projects.PlaceOf(_workspace.StartupProject).Project,
            _                                           => null
        };

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetCmdUIContextCookie(ref Guid rguidCmdUI, out uint pdwCmdUICookie)
    {
        var known = _contexts.IndexOf(rguidCmdUI);
        if (known < 0)
        {
            known = _contexts.Count;
            _contexts.Add(rguidCmdUI);
            var cookie = (uint)known;
            UIContext.FromUIContextGuid(rguidCmdUI).UIContextChanged += (_, change) => TellContext(cookie, change.Activated);
        }

        pdwCmdUICookie = (uint)known;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int IsCmdUIContextActive(uint dwCmdUICookie, out int pfActive)
    {
        pfActive = dwCmdUICookie < _contexts.Count && UIContext.FromUIContextGuid(_contexts[(int)dwCmdUICookie]).IsActive ? 1 : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetCmdUIContext(uint dwCmdUICookie, int fActive)
    {
        if (dwCmdUICookie == 0 || dwCmdUICookie >= _contexts.Count)
        {
            return VSConstants.E_INVALIDARG;
        }

        UIContext.FromUIContextGuid(_contexts[(int)dwCmdUICookie]).IsActive = fActive != 0;

        return VSConstants.S_OK;
    }

    private void TellSelection()
    {
        var before = _selected;
        _selected = Selected;
        if (before == _selected)
        {
            return;
        }

        foreach (var listener in _listeners.Items)
        {
            listener.OnSelectionChanged(before.Project, before.Item, pMISOld: null, pSCOld: null, _selected.Project, _selected.Item, pMISNew: null, pSCNew: null);
        }
    }

    private void TellElement(VSConstants.VSSELELEMID element, object? before, object? after)
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnElementValueChanged((uint)element, before, after);
        }
    }

    private void TellContext(uint cookie, bool isActive)
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnCmdUIContextChanged(cookie, isActive ? 1 : 0);
        }
    }
}
