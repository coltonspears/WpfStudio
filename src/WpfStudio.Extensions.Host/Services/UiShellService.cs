using System.Windows.Interop;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The window: its tool windows, message boxes and commands.
/// </summary>
/// <param name="dialogs">WpfStudio's dialogs.</param>
/// <param name="frames">The frames of extensions' windows.</param>
/// <param name="commands">Runs commands.</param>
/// <param name="running">The open files.</param>
/// <param name="news">Tells extensions what happens to frames.</param>
/// <param name="menus">Shows menus.</param>
/// <param name="menuTarget">Learns what answers for the commands of an open menu.</param>
internal sealed class UiShellService(IIdeDialogs dialogs, WindowFrames frames, CommandRouter commands, IRunningDocuments running, IFrameNews news, IIdeMenus menus, MenuTarget menuTarget) : IVsUIShell, IVsUIShell2, IVsUIShell4, IVsUIShell5, IVsUIShell7
{
    /// <inheritdoc/>
    public int GetToolWindowEnum(out IEnumWindowFrames ppenum)
    {
        ppenum = new WindowFrameEnumerator(frames.All);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetDocumentWindowEnum(out IEnumWindowFrames ppenum)
    {
        ppenum = new WindowFrameEnumerator([.. running.All.Select(document => document.Frame)]);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetWindowEnum(uint type, out IEnumWindowFrames ppEnum)
    {
        var wanted = (__WindowFrameTypeFlags)type;
        IEnumerable<IVsWindowFrame> tools = wanted.HasFlag(__WindowFrameTypeFlags.WINDOWFRAMETYPE_Tool) ? frames.All : [];
        IEnumerable<IVsWindowFrame> editors = wanted.HasFlag(__WindowFrameTypeFlags.WINDOWFRAMETYPE_Document)
            ? running.All.Select(document => document.Frame)
            : [];
        ppEnum = new WindowFrameEnumerator([.. editors.Concat(tools)]);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int FindToolWindow(uint grfFTW, ref Guid rguidPersistenceSlot, out IVsWindowFrame? ppWindowFrame)
    {
        ppWindowFrame = frames.Find(rguidPersistenceSlot, grfFTW.HasFlag(__VSFINDTOOLWIN.FTW_fForceCreate));

        return ppWindowFrame is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetDialogOwnerHwnd(out nint phwnd)
    {
        phwnd = dialogs.OwnerWindow is System.Windows.Window window ? new WindowInteropHelper(window).Handle : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int EnableModeless(int fEnable) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int SetErrorInfo(int hr, string pszDescription, uint dwReserved, string pszHelpKeyword, string pszSource) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int ReportErrorInfo(int hr)
    {
        var error = System.Runtime.InteropServices.Marshal.GetExceptionForHR(hr);
        dialogs.Ask(new IdeQuestion("Extension", error?.Message ?? $"Error 0x{hr:X8}", InfoBarKind.Error, ["OK"], 0));

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetErrorInfo(out string pbstrErrText)
    {
        pbstrErrText = "";

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int ShowMessageBox(uint dwCompRole, ref Guid rclsidComp, string pszTitle, string pszText, string pszHelpFile, uint dwHelpContextID, OLEMSGBUTTON msgbtn, OLEMSGDEFBUTTON msgdefbtn, OLEMSGICON msgicon, int fSysAlert, out int pnResult)
    {
        var buttons = MessageBoxButtons.Of(msgbtn);
        var chosen = dialogs.Ask(new IdeQuestion(pszTitle ?? "", pszText ?? "", KindOf(msgicon), [.. buttons.Select(button => button.Text)], Math.Min((int)msgdefbtn, buttons.Count - 1)));
        pnResult = chosen >= 0 && chosen < buttons.Count ? buttons[chosen].Result : MessageBoxButtons.ResultOfClosing(buttons);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int ShowContextMenu(uint dwCompRole, ref Guid rclsidActive, int nMenuId, POINTS[] pos, IOleCommandTarget pCmdTrgtActive)
    {
        var menu = new CommandKey(rclsidActive, nMenuId);
        var point = pos is [var first, ..] ? new ScreenPoint(first.x, first.y) : default;

        // Extensions forget what the menu is for as soon as this returns.
        var hasOpened = menuTarget.During(pCmdTrgtActive, () => menus.Show(ShellMenus.PlaceOfMenu(menu) ?? menu.ToString(), point));

        return hasOpened ? VSConstants.S_OK : VSConstants.E_FAIL;
    }

    /// <inheritdoc/>
    public int PostExecCommand(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, ref object pvaIn)
    {
        var id = new System.ComponentModel.Design.CommandID(pguidCmdGroup, (int)nCmdID);
        var argument = pvaIn as string;
        // Posted, as the name says: the caller's own work ends first.
        ThreadHelper.Generic.BeginInvoke(() => commands.Run(id, argument));

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int UpdateCommandUI(int fImmediateUpdate)
    {
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetWaitCursor() => VSConstants.S_OK;

    /// <inheritdoc/>
    public int SaveDocDataToFile(VSSAVEFLAGS grfSave, object pPersistFile, string pszUntitledPath, out string? pbstrDocumentNew, out int pfCanceled)
    {
        pbstrDocumentNew = null;
        pfCanceled = 0;

        return VSConstants.E_NOTIMPL;
    }

    /// <inheritdoc/>
    public int GetVSSysColor(VSSYSCOLOR dwSysColIndex, out uint pdwRGBval)
    {
        pdwRGBval = ToWin32(VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBackgroundColorKey));

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetVSSysColorEx(int dwSysColIndex, out uint pdwRGBval)
    {
        pdwRGBval = 0;
        if (VsColors.GetColorBaseKey(dwSysColIndex) is not { } name)
        {
            return VSConstants.E_INVALIDARG;
        }

        pdwRGBval = ToWin32(VSColorTheme.GetThemedColor(new ThemeResourceKey(EnvironmentColors.Category, name, ThemeResourceKeyType.BackgroundColor)));

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int RefreshPropertyBrowser(int dispid) => VSConstants.S_OK;

    /// <inheritdoc/>
    public uint GetThemedColor(ref Guid colorCategory, string colorName, uint colorType)
    {
        var kind = colorType == (uint)__THEMEDCOLORTYPE.TCT_Foreground ? ThemeResourceKeyType.ForegroundColor : ThemeResourceKeyType.BackgroundColor;
        var color = VSColorTheme.GetThemedColor(new ThemeResourceKey(colorCategory, colorName, kind));

        return ToWin32(color) | ((uint)color.A << 24);
    }

    /// <inheritdoc/>
    public bool ThemeWindow(nint hwnd) => false;

    /// <inheritdoc/>
    public uint AdviseWindowFrameEvents(IVsWindowFrameEvents eventSink)
    {
        news.Listeners.Add(eventSink, out var cookie);

        return cookie;
    }

    /// <inheritdoc/>
    public void UnadviseWindowFrameEvents(uint cookie) => news.Listeners.Remove(cookie);

    private static InfoBarKind KindOf(OLEMSGICON icon) => icon switch
    {
        OLEMSGICON.OLEMSGICON_CRITICAL      => InfoBarKind.Error,
        OLEMSGICON.OLEMSGICON_WARNING       => InfoBarKind.Warning,
        _                                   => InfoBarKind.Information
    };

    // Windows keeps the red part in the lowest byte.
    private static uint ToWin32(System.Drawing.Color color) => color.R | ((uint)color.G << 8) | ((uint)color.B << 16);
}
