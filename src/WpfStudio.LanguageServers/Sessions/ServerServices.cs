using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.LanguageServers.Connection;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// What servers need of the window.
/// </summary>
/// <param name="Documents">The open files.</param>
/// <param name="Workspace">The open solution.</param>
/// <param name="Problems">Where problems are shown.</param>
/// <param name="InfoBars">Where messages to the user go.</param>
/// <param name="Output">Where the log goes.</param>
/// <param name="Ui">The UI thread.</param>
internal sealed record ServerServices(
    IIdeDocuments Documents,
    IIdeWorkspace Workspace,
    IIdeProblems Problems,
    IIdeInfoBars InfoBars,
    IIdeOutput Output,
    IUiContext Ui);
