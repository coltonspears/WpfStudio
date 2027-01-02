using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Generators;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Solutions;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// The automation model (EnvDTE): hands out its objects, always the same one for the same thing.
/// </summary>
internal interface IAutomation : IProjectAutomation
{
    /// <summary>
    /// The top of the model.
    /// </summary>
    EnvDTE.DTE Dte { get; }

    /// <summary>
    /// The parts of the window.
    /// </summary>
    IdeServices Ide { get; }

    /// <summary>
    /// The open projects.
    /// </summary>
    IOpenProjects Projects { get; }

    /// <summary>
    /// The open files.
    /// </summary>
    IRunningDocuments Running { get; }

    /// <summary>
    /// Runs custom tools.
    /// </summary>
    ICustomTools CustomTools { get; }

    /// <summary>
    /// The templates of extensions.
    /// </summary>
    IExtensionTemplates Templates { get; }

    /// <summary>
    /// Runs commands.
    /// </summary>
    CommandRouter Commands { get; }

    /// <summary>
    /// The Output pane.
    /// </summary>
    OutputWindowService Output { get; }

    /// <summary>
    /// The automation object of an open file.
    /// </summary>
    /// <param name="document">The file.</param>
    EnvDTE.Document Of(RunningDocument document);

    /// <summary>
    /// The automation object of the file or project at a path. Null when it is in no project.
    /// </summary>
    /// <param name="path">The file.</param>
    EnvDTE.ProjectItem? ItemAt(string path);
}
