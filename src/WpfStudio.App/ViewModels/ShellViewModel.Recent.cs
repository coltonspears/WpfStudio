using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>Ways back to what one was just working on, and the commands that move within the active file.</summary>
public sealed partial class ShellViewModel
{
    private const int RecentFileLimit = 40;
    private readonly List<string> _recentFiles = [];
    private readonly EditHistory _edited = new();

    partial void OnActiveDocumentChanged(EditorViewModel? oldValue, EditorViewModel? newValue)
    {
        if (oldValue is not null) oldValue.State.ContentChanged -= RecordEdit;
        if (newValue is null) return;
        newValue.State.ContentChanged += RecordEdit;
        RememberRecent(newValue.State.Path);
        Explorer.Track(newValue.State.Path);
    }

    private void RememberRecent(string file)
    {
        _recentFiles.RemoveAll(path => path.Equals(file, StringComparison.OrdinalIgnoreCase));
        _recentFiles.Insert(0, file);
        if (_recentFiles.Count > RecentFileLimit) _recentFiles.RemoveAt(RecentFileLimit);
    }

    private void RecordEdit(object? sender, EventArgs args) { if (sender is DocumentState state) { _edited.Record(new(state.Path, state.CaretOffset, state.CaretLine)); RecordEditPlace(state); } }

    /// <summary>The files that were in front, the latest first, without the one that is now and those that are gone.</summary>
    private IReadOnlyList<string> RecentFiles() =>
        _recentFiles.Where(path => !path.Equals(ActiveTab?.ContentId, StringComparison.OrdinalIgnoreCase) && (_store.Find(path) is not null || File.Exists(path))).ToArray();

    [RelayCommand(AllowConcurrentExecutions = false)] private Task LastEditAsync() => GuardAsync(async () =>
    {
        while (_edited.Previous(CurrentLocation()) is { } edit)
        {
            if (_store.Find(edit.Path) is null && !File.Exists(edit.Path)) { _edited.Forget(edit.Path); continue; }
            RecordNavigationOrigin();
            await ReplayLocationAsync(edit);
            return;
        }
        Status = "Nothing has been edited yet";
    });

    [RelayCommand] private void ShowRecentFiles() => Palette.OpenRecent();
    [RelayCommand] private void ShowFileStructure() => Palette.OpenOutline();
    [RelayCommand] private void ExtendSelection() => ActiveDocument?.ResizeSelection(extend: true);
    [RelayCommand] private void ShrinkSelection() => ActiveDocument?.ResizeSelection(extend: false);
    [RelayCommand] private void NextIssue() => GoToIssue(forward: true);
    [RelayCommand] private void PreviousIssue() => GoToIssue(forward: false);
    private void GoToIssue(bool forward)
    {
        if (ActiveDocument is not { } document) { Status = "Open a file to go through its problems"; return; }
        RecordNavigationOrigin();
        if (!document.GoToIssue(forward)) Status = "No problems in " + document.FileName;
    }
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task NextErrorAsync() => GoToErrorAsync(forward: true);
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task PreviousErrorAsync() => GoToErrorAsync(forward: false);
    /// <summary>Goes through the errors of the whole workspace, whichever file they are in, and marks the one reached in Problems.</summary>
    private async Task GoToErrorAsync(bool forward)
    {
        var place = ActiveDocument?.State;
        if (Problems.ErrorBeside(place?.Path, place?.CaretLine ?? 0, place?.CaretColumn ?? 0, forward) is not var (error, number, count))
        {
            Status = "No errors in the workspace";
            return;
        }
        await NavigateDiagnosticAsync(error);
        if (Problems.Visible.Contains(error)) Problems.Selected = error;
        // Where the navigation could not go there, what it said about it stays.
        if (ActiveDocument?.State is { } reached && reached.CaretLine == error.Line && reached.Path.Equals(error.Path, StringComparison.OrdinalIgnoreCase))
            Status = $"Error {number} of {count}: {error.Message}";
    }
}
