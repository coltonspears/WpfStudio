using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// Open files as extensions see them.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class DocumentTests(UiThread ui)
{
    [Fact]
    public Task OpenedFileHasItsPlaceInTheProject() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var path = host.Workspace.PathOf("App", "A.cs");

        VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, path, Guid.Empty, out var project, out var item, out var frame);

        ErrorHandler.ThrowOnFailure(project.GetCanonicalName(item, out var name));
        ErrorHandler.ThrowOnFailure(frame.GetProperty((int)__VSFPROPID.VSFPROPID_pszMkDocument, out var shown));
        Assert.Equal(path, name);
        Assert.Equal(path, shown);
        Assert.True(VsShellUtilities.IsDocumentOpen(ServiceProvider.GlobalProvider, path, Guid.Empty, out _, out _, out var found));
        Assert.Same(frame, found);
    });

    [Fact]
    public Task TableTellsWhatHappensToFiles() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var table = host.Service<SVsRunningDocumentTable, IVsRunningDocumentTable>();
        var seen = new SeenDocuments((IVsRunningDocumentTable4)table);
        table.AdviseRunningDocTableEvents(seen, out _);

        VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, host.Workspace.PathOf("App", "A.cs"), Guid.Empty, out _, out _, out var frame);
        ErrorHandler.ThrowOnFailure(table.SaveDocuments((uint)__VSSLNSAVEOPTIONS.SLNSAVEOPT_SaveIfDirty, null, VSConstants.VSITEMID_ROOT, 0));
        ((MemoryDocument)host.Workspace.Active!).IsDirty = true;
        ErrorHandler.ThrowOnFailure(table.SaveDocuments((uint)__VSSLNSAVEOPTIONS.SLNSAVEOPT_SaveIfDirty, null, VSConstants.VSITEMID_ROOT, 0));
        ErrorHandler.ThrowOnFailure(frame.CloseFrame((uint)__FRAMECLOSE.FRAMECLOSE_NoSave));

        Assert.Equal(["first lock A.cs", "show first", "show", "saving", "saved", "last unlock A.cs"], seen.Calls);
    });

    [Fact]
    public Task OpenInAProvisionalScopeUsesThePreviewTab() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs", "B.cs");

        using (new NewDocumentStateScope(__VSNEWDOCUMENTSTATE2.NDS_TryProvisional, VSConstants.NewDocumentStateReason.Navigation))
        {
            VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, host.Workspace.PathOf("App", "A.cs"), Guid.Empty, out _, out _, out _);
        }

        VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, host.Workspace.PathOf("App", "B.cs"), Guid.Empty, out _, out _, out _);

        Assert.Equal(["preview A.cs"], host.Workspace.Calls);
    });

    [Fact]
    public Task RunningDocumentTableOpenFileGivesItsPlaceAndText() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var path = host.Workspace.PathOf("App", "A.cs");
        VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, path, Guid.Empty, out _, out var item, out _);
        var table = new RunningDocumentTable();

        var document = Assert.Single(table);
        table.FindDocument(path, out var project, out var found, out var cookie);

        Assert.Equal(path, document.Moniker);
        Assert.Equal(document.DocCookie, cookie);
        Assert.Equal(item, found);
        Assert.Same(document.Hierarchy, project);
        Assert.Equal(await File.ReadAllTextAsync(path), table.GetRunningDocumentContents(path));
    });

    [Fact]
    public Task RunningDocumentTableClosedFileIsNotFound() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");

        var found = new RunningDocumentTable().FindDocument(host.Workspace.PathOf("App", "A.cs"), out var cookie);

        Assert.Null(found);
        Assert.Equal(VSConstants.VSCOOKIE_NIL, cookie);
    });

    [Fact]
    public Task GetTextViewOfAFileThatWasNeverShownGivesNone() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, host.Workspace.PathOf("App", "A.cs"), Guid.Empty, out _, out _, out var frame);

        Assert.Null(VsShellUtilities.GetTextView(frame));
    });

    [Fact]
    public Task ErrorsOfAnExtensionAreShownUntilItGoes() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        using (var errors = new ErrorListProvider(ServiceProvider.GlobalProvider) { ProviderName = "Sample" })
        {
            var error = new ErrorTask { Text = "Wrong", ErrorCategory = TaskErrorCategory.Warning, Document = @"C:\A.cs", Line = 4, Column = 2 };
            errors.Tasks.Add(error);
            errors.Show();

            var shown = Assert.Single(host.Workspace.All);
            Assert.Equal(("Wrong", 5, 3), (shown.Text, shown.Line, shown.Column));
            Assert.Contains("problems", host.Workspace.Calls);
        }

        Assert.Empty(host.Workspace.All);
    });

    private sealed class SeenDocuments(IVsRunningDocumentTable4 table) : IVsRunningDocTableEvents3
    {
        public List<string> Calls { get; } = [];

        public int OnAfterFirstDocumentLock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining) => Add($"first lock {Path.GetFileName(table.GetDocumentMoniker(docCookie))}");

        public int OnBeforeLastDocumentUnlock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining) => Add($"last unlock {Path.GetFileName(table.GetDocumentMoniker(docCookie))}");

        public int OnAfterSave(uint docCookie) => Add("saved");

        public int OnAfterAttributeChange(uint docCookie, uint grfAttribs) => VSConstants.S_OK;

        public int OnBeforeDocumentWindowShow(uint docCookie, int fFirstShow, IVsWindowFrame pFrame) => Add(fFirstShow == 1 ? "show first" : "show");

        public int OnAfterDocumentWindowHide(uint docCookie, IVsWindowFrame pFrame) => VSConstants.S_OK;

        public int OnAfterAttributeChangeEx(uint docCookie, uint grfAttribs, IVsHierarchy pHierOld, uint itemidOld, string pszMkDocumentOld, IVsHierarchy pHierNew, uint itemidNew, string pszMkDocumentNew) => VSConstants.S_OK;

        public int OnBeforeSave(uint docCookie) => Add("saving");

        private int Add(string call)
        {
            Calls.Add(call);

            return VSConstants.S_OK;
        }
    }
}
