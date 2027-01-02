using WpfStudio.Extensibility.Ide.Debugging;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Building;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// The parts of the window that the automation model is made from.
/// </summary>
/// <param name="Workspace">The open solution.</param>
/// <param name="Documents">The open documents.</param>
/// <param name="Build">Builds.</param>
/// <param name="Problems">The Problems pane.</param>
/// <param name="Status">The status bar.</param>
/// <param name="Theme">Colors.</param>
/// <param name="Dialogs">The window itself.</param>
/// <param name="Browser">Opens web pages.</param>
/// <param name="CustomTools">What projects say about custom tools.</param>
/// <param name="Debugger">The debugger.</param>
internal sealed record IdeServices(
    IIdeWorkspace Workspace,
    IIdeDocuments Documents,
    IIdeBuild Build,
    IIdeProblems Problems,
    IIdeStatus Status,
    IIdeTheme Theme,
    IIdeDialogs Dialogs,
    IIdeBrowser Browser,
    IIdeCustomTools CustomTools,
    IIdeDebugger Debugger);
