using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.Shell.ServiceBroker;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Host.Brokered;
using WpfStudio.Extensions.Host.NewModel.Commands;
using WpfStudio.Extensions.Host.NewModel.Conditions;
using WpfStudio.Extensions.Host.NewModel.Editors;
using WpfStudio.Extensions.Host.NewModel.Windows;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// What an extension of the newer model needs of WpfStudio to run.
/// </summary>
/// <param name="Services">What the extension itself can use.</param>
/// <param name="Container">Takes the services that it offers to others.</param>
/// <param name="Promises">Knows of services whose extension doesn't run yet.</param>
/// <param name="Registry">Takes what it adds to the window.</param>
/// <param name="Panes">WpfStudio's panes.</param>
/// <param name="Conditions">Knows when things are shown.</param>
/// <param name="Contexts">Knows what is active as a command starts.</param>
/// <param name="ToolWindows">Its tool windows.</param>
/// <param name="Editors">What it adds to editors.</param>
/// <param name="Kinds">The kinds of files.</param>
/// <param name="Servers">The language servers.</param>
/// <param name="Files">The files without code that it brings.</param>
/// <param name="Troubles">Hears of what goes wrong.</param>
internal sealed record ModelParts(
    IModelServices Services,
    IBrokeredServiceContainer Container,
    IServicePromises Promises,
    IContributionRegistry Registry,
    IIdePanes Panes,
    ModelConditions Conditions,
    ClientContexts Contexts,
    ToolWindowTable ToolWindows,
    ModelEditors Editors,
    DocumentKinds Kinds,
    ILanguageServers Servers,
    IExtensionFiles Files,
    ITroubles Troubles);
