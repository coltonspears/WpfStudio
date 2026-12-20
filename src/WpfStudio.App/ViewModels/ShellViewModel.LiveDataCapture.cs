using System.IO;
using System.Text.RegularExpressions;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Inspection;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.PreviewData;

namespace WpfStudio.App.ViewModels;

/// <summary>Live XAML's Capture as preview data: finding the view's XAML, and reviewing, applying and saving the captured file.</summary>
public sealed partial class ShellViewModel : ILiveDataCaptureHost
{
    // A solution's XAML is searched for an x:Class only when the WPF index has not been built; this bounds that search.
    private const int MaximumScannedXamlFiles = 4000;

    async Task<(IReadOnlyList<LiveDataCaptureTarget> Targets, string? Problem)> ILiveDataCaptureHost.FindLiveDataTargetsAsync(IReadOnlyList<string> viewTypes, string? rootType, CancellationToken token)
    {
        if (Workspace is not { } workspace) return ([], "Open the application's solution to save its data as preview data.");
        if (viewTypes.Count == 0)
            return ([], "This element's data comes from a template or a container, not from a view with its own XAML. Select an element inside a Window, Page or UserControl and capture again.");
        var files = workspace.Projects.SelectMany(project => project.Files).Where(file => file.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            .Select(file => file.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var targets = new List<LiveDataCaptureTarget>();
        var skipped = new List<string>();
        foreach (string viewType in viewTypes.Distinct(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            string? path = WpfExplorer.Index?.Items.Where(item => item.Line == 1 && item.Name == viewType && files.Contains(item.Path, StringComparer.OrdinalIgnoreCase))
                .Select(item => item.Path).FirstOrDefault() ?? await FindXamlClassAsync(files, viewType, token);
            if (path is null) continue;
            var owners = workspace.Projects.Where(project => project.Files.Any(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
                .DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase).ToArray();
            if (owners.Length != 1)
            {
                skipped.Add($"{Path.GetFileName(path)} belongs to {owners.Length} projects");
                continue;
            }
            var project = owners[0];
            string text = _store.Find(path)?.Content ?? await File.ReadAllTextAsync(path, token);
            string? existing = XamlDesignDataEditService.DesignDataSource(text);
            string projectDirectory = Path.GetDirectoryName(project.ProjectPath)!;
            targets.Add(new(viewType, path, project.ProjectPath, project.AssemblyName ?? Path.GetFileNameWithoutExtension(project.ProjectPath), existing,
                LiveDataFileLocation.DefaultPath(path, projectDirectory, existing, rootType)));
        }
        if (targets.Count > 0) return (targets, null);
        return ([], $"No XAML file in the open solution declares x:Class for {string.Join(", ", viewTypes.Select(type => type[(type.LastIndexOf('.') + 1)..]))}"
            + (skipped.Count > 0 ? $" that belongs to one project ({string.Join("; ", skipped)})" : "") + ". Open the application's solution, or select an element inside one of its views.");
    }

    /// <summary>The XAML file whose root declares this x:Class, read from open buffers or disk.</summary>
    private async Task<string?> FindXamlClassAsync(IReadOnlyList<string> files, string viewType, CancellationToken token)
    {
        var pattern = new Regex(@"x:Class\s*=\s*[""']" + Regex.Escape(viewType) + @"[""']", RegexOptions.CultureInvariant);
        foreach (string file in files.Take(MaximumScannedXamlFiles))
        {
            token.ThrowIfCancellationRequested();
            string text;
            try
            {
                text = _store.Find(file)?.Content ?? await File.ReadAllTextAsync(file, token);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (pattern.IsMatch(text)) return file;
        }
        return null;
    }

    async Task<LiveDataSaveOutcome> ILiveDataCaptureHost.SaveLiveDataAsync(LiveDataCaptureTarget target, string dataPath, LiveDataWriteResult file, CancellationToken token)
    {
        if (file.Text is null) return new(false, file.Error ?? "There is no data to save.");
        if (IsPreviewOpen) return new(false, "Finish the open change review, then save the captured data.");
        string source = LiveDataFileLocation.Source(target.ViewPath, target.ProjectDirectory, dataPath);
        var outcome = new LiveDataSaveOutcome(false, "Saving the captured data was cancelled.");
        bool projectChanged = false;
        await _verifiedEdits.ReleasingOpenedTargetsAsync([target.ViewPath, target.ProjectPath, dataPath], async () =>
        {
            var view = _store.Find(target.ViewPath) ?? await _store.OpenAsync(target.ViewPath, token);
            var project = _store.Find(target.ProjectPath) ?? await _store.OpenAsync(target.ProjectPath, token);
            var data = _store.Find(dataPath) ?? (File.Exists(dataPath) ? await _store.OpenAsync(dataPath, token) : null);
            token.ThrowIfCancellationRequested();
            var declaration = XamlDesignDataEditService.CreateFileEdit(new(view.Path, view.Content, view.Version, source));
            if (!declaration.Success)
            {
                outcome = new(false, declaration.Error ?? declaration.Explanation);
                return;
            }
            var changes = new List<FileChange>
            {
                new(dataPath, data?.Content ?? "", file.Text, data is null ? "New design data file" : "Captured data replaces the file's values"),
                new(view.Path, view.Content, WorkspaceEditTransaction.ApplyTextEdits(view.Content, declaration.Edit!.Edits), "Declare the captured data as d:DataContext")
            };
            var listing = new ProjectFileEditor(project.Path, project.Content).ListDesignData(dataPath, file.Creatable);
            if (listing is not null) changes.Add(listing);
            bool viewWasSaved = !view.IsDirty;
            var remembered = changes.Select(change => (Path: change.Path, Document: _store.Find(change.Path), change.Before)).ToArray();
            // Every file must still hold what the review showed: the transaction refuses the change otherwise.
            bool Current() => remembered.All(entry => ReferenceEquals(_store.Find(entry.Path), entry.Document) && (entry.Document?.Content ?? "") == entry.Before);
            string notes = "The view's d:DataContext is ignored when the application is built and run. "
                + (file.Creatable ? "The designer builds the data with its types' constructors." : "The designer reads the data without running constructors.")
                + (file.Notes.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, file.Notes.Take(12)) : "");
            switch (await _verifiedEdits.ReviewAsync("Save live data as preview data", changes, notes, Current))
            {
                case VerifiedEditReview.Unchanged:
                    outcome = new(true, "The view already reads this data; nothing changed.");
                    return;
                case VerifiedEditReview.Declined:
                    outcome = new(false, "Nothing was saved.");
                    return;
                case VerifiedEditReview.StaleBeforeReview or VerifiedEditReview.StaleAfterReview:
                    outcome = new(false, "A file changed while the change was prepared or reviewed. Capture again.");
                    return;
            }
            await _edits.ApplyAsync(changes, _lifetime.Token, Current);
            // The data and project files are written at once: the designer reads design data from disk, and the project model reads
            // the project file from disk. The view is saved too unless it held unsaved edits of its own, which stay for the user to save.
            var saved = new List<FileChange>();
            try
            {
                foreach (var change in changes.Where(change => change.Before != change.After && (viewWasSaved || !change.Path.Equals(view.Path, StringComparison.OrdinalIgnoreCase))))
                {
                    await SaveChangedFileAsync(change.Path);
                    saved.Add(change);
                }
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                throw new IOException(failure.Message + " " + await RestoreUnsavedChangesAsync(changes, saved), failure);
            }
            projectChanged = listing is not null;
            AddDocument(view);
            outcome = new(true, $"Saved {Path.GetFileName(dataPath)} and declared it on {Path.GetFileName(view.Path)}"
                + (viewWasSaved ? "." : "; save the view to keep the declaration.") + " Open in designer to see the view with this data.");
        });
        // The project model learns of the new item from the project file on disk.
        if (projectChanged) await WorkspaceMutatedAsync();
        return outcome;
    }

    async Task<string?> ILiveDataCaptureHost.OpenLiveDataInDesignerAsync(string viewPath)
    {
        await OpenDocumentAsync(viewPath);
        var editor = Documents.FirstOrDefault(document => document.State.Path.Equals(viewPath, StringComparison.OrdinalIgnoreCase));
        if (editor is null) return "The view could not be opened.";
        return await OpenDesignerForAsync(editor, showTool: true, () => true);
    }
}
