using System.Reflection;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Host.Automation;
using WpfStudio.Extensions.Host.Automation.Builds;
using WpfStudio.Extensions.Host.Automation.Debugging;
using WpfStudio.Extensions.Host.Automation.Commands;
using WpfStudio.Extensions.Host.Automation.Happenings;
using WpfStudio.Extensions.Host.Automation.Panes;
using WpfStudio.Extensions.Host.Automation.Projects;
using WpfStudio.Extensions.Host.Automation.Texts;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Solutions;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The objects that stand for a part of a large interface.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class PartialObjectTests(UiThread ui)
{
    /// <summary>
    /// Every class that answers for an interface, with the interface.
    /// </summary>
    public static TheoryData<Type, Type> Targets => new()
    {
        { typeof(ProjectObject), typeof(IProjectHierarchy) },
        { typeof(SolutionService), typeof(ISolutionObject) },
        { typeof(BuildManagerService), typeof(IBuildManagerObject) },
        { typeof(DocumentTableService), typeof(IDocumentTableObject) },
        { typeof(OpenDocumentService), typeof(IVsUIShellOpenDocument) },
        { typeof(EditPermissionService), typeof(IVsQueryEditQuerySave2) },
        { typeof(DteAutomation), typeof(IDteObject) },
        { typeof(PropertiesAutomation), typeof(EnvDTE.Properties) },
        { typeof(PropertyAutomation), typeof(EnvDTE.Property) },
        { typeof(UndoAutomation), typeof(EnvDTE.UndoContext) },
        { typeof(SolutionAutomation), typeof(ISolutionObjects) },
        { typeof(GlobalsAutomation), typeof(EnvDTE.Globals) },
        { typeof(ProjectsAutomation), typeof(EnvDTE.Projects) },
        { typeof(ProjectAutomation), typeof(EnvDTE.Project) },
        { typeof(ProjectItemsAutomation), typeof(EnvDTE.ProjectItems) },
        { typeof(ProjectItemAutomation), typeof(EnvDTE.ProjectItem) },
        { typeof(DocumentsAutomation), typeof(EnvDTE.Documents) },
        { typeof(DocumentAutomation), typeof(EnvDTE.Document) },
        { typeof(TextDocumentAutomation), typeof(EnvDTE.TextDocument) },
        { typeof(TextPointAutomation), typeof(ITextPointObjects) },
        { typeof(TextSelectionAutomation), typeof(EnvDTE.TextSelection) },
        { typeof(BuildAutomation), typeof(EnvDTE80.SolutionBuild2) },
        { typeof(SolutionConfigurationAutomation), typeof(EnvDTE80.SolutionConfiguration2) },
        { typeof(ConfigurationsAutomation), typeof(EnvDTE.ConfigurationManager) },
        { typeof(ConfigurationAutomation), typeof(EnvDTE.Configuration) },
        { typeof(DebuggerAutomation), typeof(EnvDTE80.Debugger2) },
        { typeof(CommandsAutomation), typeof(EnvDTE80.Commands2) },
        { typeof(CommandAutomation), typeof(EnvDTE.Command) },
        { typeof(CommandBarsAutomation), typeof(Microsoft.VisualStudio.CommandBars.CommandBars) },
        { typeof(EventsAutomation), typeof(EnvDTE80.Events2) },
        { typeof(StatusBarAutomation), typeof(EnvDTE.StatusBar) },
        { typeof(ItemOperationsAutomation), typeof(EnvDTE.ItemOperations) },
        { typeof(SelectedItemsAutomation), typeof(EnvDTE.SelectedItems) },
        { typeof(SelectedItemAutomation), typeof(EnvDTE.SelectedItem) },
        { typeof(MainWindowAutomation), typeof(EnvDTE80.Window2) },
        { typeof(DocumentWindowAutomation), typeof(EnvDTE80.Window2) },
        { typeof(PaneWindowAutomation), typeof(EnvDTE80.Window2) },
        { typeof(WindowsAutomation), typeof(EnvDTE.Windows) },
        { typeof(ToolWindowsAutomation), typeof(EnvDTE80.ToolWindows) },
        { typeof(ErrorListAutomation), typeof(EnvDTE80.ErrorList) },
        { typeof(ErrorItemsAutomation), typeof(EnvDTE80.ErrorItems) },
        { typeof(ErrorItemAutomation), typeof(EnvDTE80.ErrorItem) },
        { typeof(OutputWindowAutomation), typeof(EnvDTE.OutputWindow) },
        { typeof(OutputPanesAutomation), typeof(EnvDTE.OutputWindowPanes) },
        { typeof(OutputPaneAutomation), typeof(EnvDTE.OutputWindowPane) },
        { typeof(SolutionExplorerAutomation), typeof(EnvDTE.UIHierarchy) },
        { typeof(ExplorerItemAutomation), typeof(EnvDTE.UIHierarchyItem) }
    };

    /// <summary>
    /// A member whose name or parameters are wrong would never be called, and nothing else would say so.
    /// </summary>
    /// <param name="target">The class.</param>
    /// <param name="shown">The interface.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public void EveryMemberAnswersForOneOfTheInterface(Type target, Type shown)
    {
        Type[] interfaces = [shown, .. shown.GetInterfaces()];
        var answered = interfaces
            .SelectMany(type => type.GetMethods())
            .Select(asked => PartialObject.Find(target, asked))
            .ToHashSet();
        string[] own = ["get_Interface", "get_Id", "get_Project", "get_Tree", "get_UniqueName", "get_Active", "Receive", "Update", "Read", "Add", "Remove", "ItemOf", "ToString", "Equals", "GetHashCode", "get_Frame"];

        var unused = target.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(method => !answered.Contains(method) && !own.Contains(method.Name) && method.GetBaseDefinition() == method)
            .Select(method => method.ToString());

        Assert.Empty(unused);
    }

    [Fact]
    public Task MemberThatIsMissingSaysSo() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var solution = host.Service<SVsSolution, IVsSolution>();
        var dte = host.Service<EnvDTE.DTE, EnvDTE.DTE>();

        Assert.Equal(VSConstants.E_NOTIMPL, solution.GetProjectInfoOfProjref("x", 0, out var information));
        Assert.Null(information);
        Assert.Throws<NotImplementedException>(dte.Debugger.SetNextStatement);
        dte.Events.SolutionEvents.Renamed += _ => { };
    });
}
