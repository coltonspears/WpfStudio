using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Internal.VisualStudio.PlatformUI;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The open solution as extensions see it.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class SolutionTests(UiThread ui)
{
    [Fact]
    public Task ProjectsAreFoundByEveryNameTheyHave() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var solution = host.Service<SVsSolution, IVsSolution>();
        var id = new Guid("11111111-2222-3333-4444-555555555555");

        ErrorHandler.ThrowOnFailure(solution.GetProjectOfGuid(ref id, out var byId));
        ErrorHandler.ThrowOnFailure(solution.GetProjectOfUniqueName(@"App\App.csproj", out var byName));
        ErrorHandler.ThrowOnFailure(solution.GetUniqueNameOfProject(byId, out var name));
        ErrorHandler.ThrowOnFailure(solution.GetSolutionInfo(out var folder, out var file, out _));

        Assert.Same(byId, byName);
        Assert.Equal(@"App\App.csproj", name);
        Assert.Equal(host.Workspace.PathOf("Sample.sln"), file);
        Assert.EndsWith(@"\", folder, StringComparison.Ordinal);
        Assert.Equal(["App", "Library"], ProjectsOf(solution).Select(project => Read<string>(project, VSConstants.VSITEMID_ROOT, __VSHPROPID.VSHPROPID_Name)));
    });

    [Fact]
    public Task TreeIsWalkedFromParentToChildAndBack() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show(@"Views\Main.cs", @"Views\Other.cs", "Program.cs");
        var project = ProjectsOf(host.Service<SVsSolution, IVsSolution>())[0];

        var folder = Id(project, VSConstants.VSITEMID_ROOT, __VSHPROPID.VSHPROPID_FirstChild);
        var program = Id(project, folder, __VSHPROPID.VSHPROPID_NextSibling);
        var main = Id(project, folder, __VSHPROPID.VSHPROPID_FirstChild);
        var other = Id(project, main, __VSHPROPID.VSHPROPID_NextSibling);

        Assert.Equal("Views", Read<string>(project, folder, __VSHPROPID.VSHPROPID_Name));
        Assert.Equal("Program.cs", Read<string>(project, program, __VSHPROPID.VSHPROPID_Name));
        Assert.Equal("Other.cs", Read<string>(project, other, __VSHPROPID.VSHPROPID_Name));
        Assert.Equal(VSConstants.VSITEMID_NIL, Id(project, other, __VSHPROPID.VSHPROPID_NextSibling));
        Assert.Equal(folder, Id(project, other, __VSHPROPID.VSHPROPID_Parent));
        ErrorHandler.ThrowOnFailure(project.ParseCanonicalName(host.Workspace.PathOf("App", "Views", "Main.cs"), out var parsed));
        Assert.Equal(main, parsed);
    });

    [Theory]
    [InlineData("CSharp", true)]
    [InlineData("csharp + Managed", true)]
    [InlineData("CSharp & !VB", true)]
    [InlineData("VB | Nothing", false)]
    public Task IsCapabilityMatchProjectAnswersFromItsCapabilities(string expression, bool matches) => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var project = ProjectsOf(host.Service<SVsSolution, IVsSolution>())[0];

        Assert.Equal(matches, PackageUtilities.IsCapabilityMatch(project, expression));
    });

    [Fact]
    public Task HierarchyUtilitiesItemsOfAProjectTellsWhatTheyAre() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show(@"Views\Main.cs");
        var project = ProjectsOf(host.Service<SVsSolution, IVsSolution>())[0];
        var folder = Id(project, VSConstants.VSITEMID_ROOT, __VSHPROPID.VSHPROPID_FirstChild);
        var file = Id(project, folder, __VSHPROPID.VSHPROPID_FirstChild);

        var items = host.Get<IVsHierarchyItemManager>();
        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { Solution = host.Workspace.Solution?.Path }));

        Assert.True(HierarchyUtilities.IsSolutionOpen);
        Assert.True(HierarchyUtilities.IsProject(items.GetHierarchyItem(project, VSConstants.VSITEMID_ROOT).HierarchyIdentity));
        Assert.True(HierarchyUtilities.IsPhysicalFolder(items.GetHierarchyItem(project, folder).HierarchyIdentity));
        Assert.True(HierarchyUtilities.IsPhysicalFile(items.GetHierarchyItem(project, file).HierarchyIdentity));
        Assert.False(HierarchyUtilities.IsProject(items.GetHierarchyItem(project, file).HierarchyIdentity));
        Assert.Equal("Main.cs", HierarchyUtilities.GetHierarchyProperty<string>(project, file, (int)__VSHPROPID.VSHPROPID_Name));
        Assert.False(HierarchyUtilities.TryGetHierarchyProperty<Guid>(project, file, (int)__VSHPROPID.VSHPROPID_Name, out _));
    });

    [Fact]
    public Task RefreshKeepsProjectsAndNumbers() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs", "C.cs");
        var solution = host.Service<SVsSolution, IVsSolution>();
        var project = ProjectsOf(solution)[0];
        ErrorHandler.ThrowOnFailure(project.ParseCanonicalName(host.Workspace.PathOf("App", "C.cs"), out var before));
        var seen = new SeenItems(project);
        project.AdviseHierarchyEvents(seen, out _);

        host.Workspace.Show("B.cs", "C.cs");

        ErrorHandler.ThrowOnFailure(project.ParseCanonicalName(host.Workspace.PathOf("App", "C.cs"), out var after));
        Assert.Same(project, ProjectsOf(solution)[0]);
        Assert.Equal(before, after);
        Assert.Equal(["removed", "added B.cs"], seen.Calls);
    });

    [Fact]
    public Task ListenersHearOfSolutionsAndProjects() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var solution = host.Service<SVsSolution, IVsSolution>();
        var seen = new SeenSolutions();
        solution.AdviseSolutionEvents(seen, out var cookie);

        host.Workspace.Show("A.cs");
        await host.Workspace.CloseAsync();
        solution.UnadviseSolutionEvents(cookie);
        host.Workspace.Show("A.cs");

        Assert.Equal(["project App", "project Library", "opened", "closing", "closing App", "closing Library", "closed"], seen.Calls);
    });

    [Theory]
    [InlineData("AssemblyName", "App")]
    [InlineData("TargetFramework", "net10.0")]
    [InlineData("TargetFileName", "App.dll")]
    [InlineData("Nullable", "enable")]
    [InlineData("OutputType", "Exe")]
    [InlineData("RootNamespace", "Own")]
    [InlineData("Product", null)]
    public Task PropertiesComeFromTheBuildAndTheProjectFile(string name, string? value) => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var project = (IVsBuildPropertyStorage)ProjectsOf(host.Service<SVsSolution, IVsSolution>())[0];

        var result = project.GetPropertyValue(name, "", (uint)_PersistStorageType.PST_PROJECT_FILE, out var read);

        Assert.Equal(value, read);
        Assert.Equal(value is not null, ErrorHandler.Succeeded(result));
    });

    [Fact]
    public Task SelectionIsTheItemInTheExplorer() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        host.Workspace.SelectedPath = host.Workspace.PathOf("App", "A.cs");
        var selection = host.Service<SVsShellMonitorSelection, IVsMonitorSelection>();

        ErrorHandler.ThrowOnFailure(selection.GetCurrentSelection(out var pointer, out var item, out _, out _));
        var project = (IVsHierarchy)System.Runtime.InteropServices.Marshal.GetObjectForIUnknown(pointer);
        System.Runtime.InteropServices.Marshal.Release(pointer);

        Assert.Same(ProjectsOf(host.Service<SVsSolution, IVsSolution>())[0], project);
        Assert.Equal("A.cs", Read<string>(project, item, __VSHPROPID.VSHPROPID_Name));
    });

    [Fact]
    public Task BuildTellsItsListeners() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var builds = host.Service<SVsSolutionBuildManager, IVsSolutionBuildManager2>();
        var seen = new SeenBuilds();
        builds.AdviseUpdateSolutionEvents(seen, out _);

        ErrorHandler.ThrowOnFailure(builds.StartSimpleUpdateSolutionConfiguration((uint)VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_BUILD, 0, 0));
        ErrorHandler.ThrowOnFailure(builds.QueryBuildManagerBusy(out var isBusy));
        await seen.Done.Task;

        Assert.Equal(1, isBusy);
        Assert.Equal(["begin", "done 1"], seen.Calls);
    });

    internal static List<IVsHierarchy> ProjectsOf(IVsSolution solution)
    {
        var any = Guid.Empty;
        ErrorHandler.ThrowOnFailure(solution.GetProjectEnum((uint)__VSENUMPROJFLAGS.EPF_LOADEDINSOLUTION, ref any, out var projects));
        var found = new List<IVsHierarchy>();
        var one = new IVsHierarchy[1];
        while (projects.Next(1, one, out var count) == VSConstants.S_OK && count == 1)
        {
            found.Add(one[0]);
        }

        return found;
    }

    private static uint Id(IVsHierarchy project, uint item, __VSHPROPID property) => unchecked((uint)Read<int>(project, item, property));

    private static T Read<T>(IVsHierarchy project, uint item, __VSHPROPID property)
    {
        ErrorHandler.ThrowOnFailure(project.GetProperty(item, (int)property, out var value));

        return Assert.IsType<T>(value);
    }

    private sealed class SeenItems(IVsHierarchy project) : IVsHierarchyEvents
    {
        public List<string> Calls { get; } = [];

        public int OnItemAdded(uint itemidParent, uint itemidSiblingPrev, uint itemidAdded)
        {
            Calls.Add($"added {Read<string>(project, itemidAdded, __VSHPROPID.VSHPROPID_Name)}");

            return VSConstants.S_OK;
        }

        public int OnItemDeleted(uint itemid)
        {
            Calls.Add("removed");

            return VSConstants.S_OK;
        }

        public int OnItemsAppended(uint itemidParent) => VSConstants.S_OK;

        public int OnPropertyChanged(uint itemid, int propid, uint flags) => VSConstants.S_OK;

        public int OnInvalidateItems(uint itemidParent) => VSConstants.S_OK;

        public int OnInvalidateIcon(IntPtr hicon) => VSConstants.S_OK;
    }

    private sealed class SeenSolutions : IVsSolutionEvents
    {
        public List<string> Calls { get; } = [];

        public int OnAfterOpenProject(IVsHierarchy pHierarchy, int fAdded) => Add($"project {Read<string>(pHierarchy, VSConstants.VSITEMID_ROOT, __VSHPROPID.VSHPROPID_Name)}");

        public int OnQueryCloseProject(IVsHierarchy pHierarchy, int fRemoving, ref int pfCancel) => VSConstants.S_OK;

        public int OnBeforeCloseProject(IVsHierarchy pHierarchy, int fRemoved) => Add($"closing {Read<string>(pHierarchy, VSConstants.VSITEMID_ROOT, __VSHPROPID.VSHPROPID_Name)}");

        public int OnAfterLoadProject(IVsHierarchy pStubHierarchy, IVsHierarchy pRealHierarchy) => VSConstants.S_OK;

        public int OnQueryUnloadProject(IVsHierarchy pRealHierarchy, ref int pfCancel) => VSConstants.S_OK;

        public int OnBeforeUnloadProject(IVsHierarchy pRealHierarchy, IVsHierarchy pStubHierarchy) => VSConstants.S_OK;

        public int OnAfterOpenSolution(object? pUnkReserved, int fNewSolution) => Add("opened");

        public int OnQueryCloseSolution(object? pUnkReserved, ref int pfCancel) => VSConstants.S_OK;

        public int OnBeforeCloseSolution(object? pUnkReserved) => Add("closing");

        public int OnAfterCloseSolution(object? pUnkReserved) => Add("closed");

        private int Add(string call)
        {
            Calls.Add(call);

            return VSConstants.S_OK;
        }
    }

    private sealed class SeenBuilds : IVsUpdateSolutionEvents
    {
        public List<string> Calls { get; } = [];

        public TaskCompletionSource Done { get; } = new();

        public int UpdateSolution_Begin(ref int pfCancelUpdate)
        {
            Calls.Add("begin");

            return VSConstants.S_OK;
        }

        public int UpdateSolution_Done(int fSucceeded, int fModified, int fCancelCommand)
        {
            Calls.Add($"done {fSucceeded}");
            Done.SetResult();

            return VSConstants.S_OK;
        }

        public int UpdateSolution_StartUpdate(ref int pfCancelUpdate) => VSConstants.S_OK;

        public int UpdateSolution_Cancel() => VSConstants.S_OK;

        public int OnActiveProjectCfgChange(IVsHierarchy pIVsHierarchy) => VSConstants.S_OK;
    }
}
