using EnvDTE;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensions.Host.Automation;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// The services that are about the open solution: its projects, documents, builds, and the automation model on top of them.
/// </summary>
/// <param name="solution">The solution.</param>
/// <param name="builds">Builds.</param>
/// <param name="debugger">The debugger.</param>
/// <param name="selection">What is selected.</param>
/// <param name="table">The running document table.</param>
/// <param name="opener">Opens documents.</param>
/// <param name="permission">Says what may be changed.</param>
/// <param name="difference">Compares files.</param>
/// <param name="automation">The automation model.</param>
/// <param name="texts">Finds editors.</param>
/// <param name="priority">The extensions that want to see commands first.</param>
/// <param name="composition">The parts of extensions.</param>
internal sealed class WorkspaceServices(
    SolutionService solution,
    BuildManagerService builds,
    DebuggerService debugger,
    SelectionService selection,
    DocumentTableService table,
    OpenDocumentService opener,
    EditPermissionService permission,
    DifferenceService difference,
    IAutomation automation,
    TextManagerService texts,
    PriorityCommands priority,
    ExtensionComposition composition) : IServiceSource
{
    /// <inheritdoc/>
    public IEnumerable<ProvidedService> Services { get; } =
    [
        new([typeof(SVsSolution), typeof(IVsSolution), typeof(IVsSolution2), typeof(IVsSolution4)], () => solution.Interface),
        new([typeof(SVsSolutionBuildManager), typeof(IVsSolutionBuildManager), typeof(IVsSolutionBuildManager2)], () => builds.Interface),
        new([typeof(SVsShellDebugger), typeof(IVsDebugger)], () => debugger.Interface),
        new([typeof(SVsShellMonitorSelection), typeof(IVsMonitorSelection)], () => selection),
        new([typeof(SVsRunningDocumentTable), typeof(IVsRunningDocumentTable), typeof(IVsRunningDocumentTable4)], () => table.Interface),
        new([typeof(SVsUIShellOpenDocument), typeof(IVsUIShellOpenDocument)], () => opener.Interface),
        new([typeof(SVsQueryEditQuerySave), typeof(IVsQueryEditQuerySave2)], () => permission.Interface),
        new([typeof(SVsDifferenceService), typeof(IVsDifferenceService)], () => difference),
        new([typeof(SDTE), typeof(DTE), typeof(_DTE), typeof(EnvDTE80.DTE2)], () => automation.Dte),
        new([typeof(SVsTextManager), typeof(VsTextManagerClass), typeof(IVsTextManager), typeof(IVsTextManager2)], () => texts),
        new([typeof(SVsRegisterPriorityCommandTarget), typeof(IVsRegisterPriorityCommandTarget)], () => priority),
        new([typeof(SComponentModel), typeof(IComponentModel)], () => composition)
    ];
}
