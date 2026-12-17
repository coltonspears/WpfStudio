using WpfStudio.App.Services;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>What the NuGet pane asks of the shell for solution-wide package edits: the change review, and the status bar.</summary>
public sealed partial class ShellViewModel
{
    Task<bool> IWorkspaceMutationHost.ReviewChangesAsync(string title, IReadOnlyList<FileChange> changes, string warnings) => PreviewAsync(title, changes, warnings);
    void IWorkspaceMutationHost.ReportStatus(string status) => Status = status;
}
