using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// What the objects of projects need from others.
/// </summary>
/// <param name="Workspace">The open solution.</param>
/// <param name="Automation">Gives the objects of EnvDTE.</param>
/// <param name="Files">Opens files.</param>
internal sealed record ProjectServices(IIdeWorkspace Workspace, Lazy<IProjectAutomation> Automation, Lazy<IFileOpener> Files);
