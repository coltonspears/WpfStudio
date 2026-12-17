using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Inspection;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The shell as the WPF tools reach it: what a view's preview is made from, and Live XAML. Everything here runs on the
/// UI thread and only reads; the preview itself runs in a process of the tools' own, not the designer's.
/// </summary>
public sealed partial class ShellViewModel : IAgentWpfShell
{
    InspectionViewModel IAgentWpfShell.LiveInspectionForAgent => LiveInspection;

    AgentPreviewSource IAgentWpfShell.PreviewSourceForAgent(string path)
    {
        var editor = OpenEditor(path);
        // The project the editor previews the file in, as the designer chooses it; else the one project that lists the file.
        var owners = Projects.Where(project => project.Files.Any(file => IsPath(file.Path, path))).ToArray();
        string? context = editor?.XamlProjectPath;
        var project = (context is null ? null
                : owners.FirstOrDefault(owner => IsPath(owner.ProjectPath, context) && owner.TargetFramework == editor!.XamlProject?.TargetFramework)
                    ?? owners.FirstOrDefault(owner => IsPath(owner.ProjectPath, context)))
            ?? owners.FirstOrDefault();
        string configuration = Configuration;
        return new(editor?.State.Content, editor?.State.IsDirty == true, project, configuration,
            project is null ? null : token => _build.ResolvePreviewReferencesAsync(project.ProjectPath, configuration, project.TargetFramework, token));
    }
}
