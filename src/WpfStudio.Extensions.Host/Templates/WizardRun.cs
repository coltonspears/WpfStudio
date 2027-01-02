using EnvDTE;
using Microsoft.VisualStudio.TemplateWizard;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// The wizards of a template while it is used.
/// </summary>
/// <param name="wizards">The wizards.</param>
internal sealed class WizardRun(IReadOnlyList<IWizard> wizards)
{
    /// <summary>
    /// Whether an exception means that the user has called it off.
    /// </summary>
    /// <param name="error">The exception.</param>
    public static bool IsCancel(Exception error) => error is WizardCancelledException or WizardBackoutException or OperationCanceledException;

    /// <summary>
    /// Lets the wizards ask their questions and change the parameters.
    /// </summary>
    /// <param name="automation">The automation model.</param>
    /// <param name="template">The template.</param>
    /// <param name="values">What stands for each parameter.</param>
    public void Start(DTE automation, ExtensionTemplate template, Dictionary<string, string> values)
    {
        foreach (var (name, value) in template.Parameters)
        {
            values[name] = TemplateText.Fill(value, values);
        }

        if (wizards.Count == 0)
        {
            return;
        }

        values["$wizarddata$"] = template.WizardData;
        foreach (var wizard in wizards)
        {
            wizard.RunStarted(automation, values, KindOf(template.Kind), [template.File]);
        }
    }

    /// <summary>
    /// Whether a file is to be made.
    /// </summary>
    /// <param name="file">The file.</param>
    public bool Takes(PlannedFile file) => wizards.All(wizard => wizard.ShouldAddProjectItem(file.Path));

    /// <summary>
    /// Tells that an item is complete.
    /// </summary>
    /// <param name="item">The item.</param>
    public void Tell(ProjectItem item)
    {
        foreach (var wizard in wizards)
        {
            wizard.ProjectItemFinishedGenerating(item);
        }
    }

    /// <summary>
    /// Tells that a project is complete.
    /// </summary>
    /// <param name="project">The project.</param>
    public void Tell(Project project)
    {
        foreach (var wizard in wizards)
        {
            wizard.ProjectFinishedGenerating(project);
        }
    }

    /// <summary>
    /// Tells that a file is about to be opened.
    /// </summary>
    /// <param name="item">The file.</param>
    public void TellOpening(ProjectItem item)
    {
        foreach (var wizard in wizards)
        {
            wizard.BeforeOpeningFile(item);
        }
    }

    /// <summary>
    /// Tells that everything is done.
    /// </summary>
    public void Finish()
    {
        foreach (var wizard in wizards)
        {
            wizard.RunFinished();
        }
    }

    private static WizardRunKind KindOf(TemplateKind kind) => kind switch
    {
        TemplateKind.Project      => WizardRunKind.AsNewProject,
        TemplateKind.ProjectGroup => WizardRunKind.AsMultiProject,
        _                         => WizardRunKind.AsNewItem
    };
}
