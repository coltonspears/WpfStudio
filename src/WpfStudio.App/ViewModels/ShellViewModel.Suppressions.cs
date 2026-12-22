using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.EditorConfig;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The Problems pane's context menu: suppress a C# problem in source or in the project's suppression file, set its rule's severity in the
/// nearest <c>.editorconfig</c>, copy its message and open its documentation. Every edit goes through the change review.
/// </summary>
public sealed partial class ShellViewModel
{
    [RelayCommand]
    private Task SuppressInSourceAsync(WorkspaceDiagnostic? diagnostic) => SuppressAsync(diagnostic, SuppressionTarget.Source);

    [RelayCommand]
    private Task SuppressInSuppressionFileAsync(WorkspaceDiagnostic? diagnostic) => SuppressAsync(diagnostic, SuppressionTarget.SuppressionFile);

    private Task SuppressAsync(WorkspaceDiagnostic? diagnostic, SuppressionTarget target) => GuardAsync(async () =>
    {
        diagnostic ??= Problems.Selected;
        if (diagnostic is not { Path: { } file } || !EditorConfigSeverityWriter.IsCSharpRule(file, diagnostic.Id))
        {
            Status = "Select a problem in a C# file to suppress it. Problems in XAML cannot be suppressed.";
            return;
        }
        if (Workspace is null)
        {
            Status = "Open the solution the file belongs to, then suppress the problem.";
            return;
        }
        var path = Path.GetFullPath(file);
        // The worker answers for the text it has; an open buffer is sent first so the problem's position is read against it.
        long version = 0;
        if (Documents.FirstOrDefault(document => document.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } editor)
        {
            await editor.SyncAsync(_lifetime.Token);
            version = editor.State.Version;
        }
        var title = target == SuppressionTarget.Source ? $"Suppress {diagnostic.Id} in source" : $"Suppress {diagnostic.Id} in GlobalSuppressions.cs";
        Status = title + "…";
        var result = await _workspace.SuppressDiagnosticAsync(new(path, version, diagnostic.Id, diagnostic.Start, diagnostic.Length, diagnostic.Line, diagnostic.Column, target), _lifetime.Token);
        if (await ReviewAndApplyAsync(title, result))
            Status = target == SuppressionTarget.Source ? $"Suppressed {diagnostic.Id} here. Save the file to keep it."
                // The worker learns of a new file when the workspace loads again; an existing one it follows as it is edited.
                : result.Documents.Any(document => document.Create) ? $"Suppressed {diagnostic.Id} in a new GlobalSuppressions.cs. Save it; Problems follows it after Tools > Reload workspace."
                : $"Suppressed {diagnostic.Id} in GlobalSuppressions.cs. Save the file to keep it.";
        else EndProgressStatus(title + "…");
    });

    /// <summary>
    /// Sets the selected problem's rule to <paramref name="severity"/> in the nearest <c>.editorconfig</c>, or in a new one at the solution's
    /// folder; for a file outside that folder, in a new one in its project's folder or beside it, since the solution's would not cover it.
    /// </summary>
    [RelayCommand]
    private Task SetRuleSeverityAsync(string? severity) => GuardAsync(async () =>
    {
        if (Problems.Selected is not { Path: { } file } diagnostic || !EditorConfigSeverityWriter.IsCSharpRule(file, diagnostic.Id))
        {
            Status = "Select a problem in a C# file to set its rule's severity.";
            return;
        }
        if (severity is null || !EditorConfigSeverityWriter.Severities.Contains(severity, StringComparer.Ordinal)) return;
        if (Workspace is null || Path.GetDirectoryName(Workspace.Path) is not { } root)
        {
            Status = "Open a solution or project first: the rule's severity goes in its .editorconfig.";
            return;
        }
        var (path, exists) = EditorConfigSeverityWriter.Target(file, root, Path.GetDirectoryName(diagnostic.ProjectPath));
        var relative = Path.GetRelativePath(Path.GetDirectoryName(path)!, Path.GetFullPath(file)).Replace('\\', '/');
        var title = $"Set {diagnostic.Id} to {severity}";
        const string note = "Builds follow the .editorconfig at once; reload the workspace for the Problems list to follow it too.";
        var applied = false;
        if (!exists && _store.Find(path) is null)
        {
            var change = new FileChange(path, "", EditorConfigSeverityWriter.Apply((string?)null, diagnostic.Id, severity, relative, root: true, newLine: Environment.NewLine), "New file");
            if (!await PreviewAsync(title, [change], note))
            {
                Status = "The rule's severity was not changed.";
                return;
            }
            await ApplyChangesAsync([change]);
            applied = await SaveEditorConfigAsync(path, wasDirty: false);
        }
        else
        {
            await _verifiedEdits.ReleasingOpenedTargetsAsync([path], async () =>
            {
                var document = await _store.OpenAsync(path);
                var wasDirty = document.IsDirty;
                var after = EditorConfigSeverityWriter.Apply(document.Content, diagnostic.Id, severity, relative, root: false);
                if (after == document.Content)
                {
                    Status = $"{diagnostic.Id} is already {severity} in {path}.";
                    return;
                }
                var change = new FileChange(path, document.Content, after, "Set the rule's severity");
                if (!await PreviewAsync(title, [change], note))
                {
                    Status = "The rule's severity was not changed.";
                    return;
                }
                await ApplyChangesAsync([change]);
                applied = await SaveEditorConfigAsync(path, wasDirty);
            });
        }
        if (applied) Status = $"Set {diagnostic.Id} to {severity} in {path}. Reload the workspace for the Problems list to follow it.";
    });

    /// <summary>
    /// Saves the <c>.editorconfig</c> just changed, since a severity only counts once it is on disk, unless it held unsaved edits of the
    /// user's own before: those are not saved behind their back, and the file is left open for them to save.
    /// </summary>
    private async Task<bool> SaveEditorConfigAsync(string path, bool wasDirty)
    {
        if (wasDirty)
        {
            Status = "The rule's severity was added to the open .editorconfig, which has other unsaved edits. Save it to apply the severity.";
            return false;
        }
        if (Documents.FirstOrDefault(document => document.State.Path.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) is not { } editor || !await SaveDocumentAsync(editor)) return false;
        RefreshEditorConfig();
        return true;
    }

    [RelayCommand]
    private void CopyProblemMessage(WorkspaceDiagnostic? diagnostic)
    {
        diagnostic ??= Problems.Selected;
        if (diagnostic is null)
        {
            Status = "Select a problem first";
            return;
        }
        Status = _clipboard.TrySetText(diagnostic.Message) ? "Problem message copied" : "Another application is using the clipboard. Try again.";
    }

    [RelayCommand]
    private void OpenProblemDocumentation(WorkspaceDiagnostic? diagnostic)
    {
        diagnostic ??= Problems.Selected;
        if (diagnostic?.HelpLink is not { } link || !ProblemsViewModel.IsWebLink(link))
        {
            Status = "This rule has no documentation page.";
            return;
        }
        _desktop.OpenUrl(link);
    }
}
