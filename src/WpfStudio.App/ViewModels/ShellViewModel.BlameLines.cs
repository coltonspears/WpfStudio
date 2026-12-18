using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Blame in every editor: the note after the caret's line (on unless turned off) and the blame margin beside every line (off
/// unless turned on). The shell keeps each open editor in step with the two toggles, which the View menu and the palette change.
/// </summary>
public sealed partial class ShellViewModel
{
    private GitBlameLineToggles? _blameLines;

    /// <summary>
    /// The two toggles, made on first use: the View menu binds them when the window loads, and their file is read then, in the
    /// background. Until it is read, editors use the defaults: the note on, the margin off.
    /// </summary>
    public GitBlameLineToggles BlameLines
    {
        get
        {
            if (_blameLines is not null) return _blameLines;
            _blameLines = new GitBlameLineToggles(Path.Combine(_paths.DataDirectory, GitBlameLineSettings.FileName), _lifetime.Token);
            _blameLines.PropertyChanged += BlameLinesToggled;
            Documents.CollectionChanged += ShowBlameLinesInOpened;
            ApplyBlameLines(Documents);
            _blameLines.LoadAsync().Forget(ReportBackgroundFault);
            return _blameLines;
        }
    }

    [RelayCommand]
    private void ToggleBlameForEveryLine()
    {
        BlameLines.ShowEveryLine = !BlameLines.ShowEveryLine;
        Status = BlameLines.ShowEveryLine ? "Blame shown beside every line of files in Git" : "Blame beside every line hidden";
    }

    [RelayCommand]
    private void ToggleCurrentLineBlame()
    {
        BlameLines.ShowCurrentLine = !BlameLines.ShowCurrentLine;
        Status = BlameLines.ShowCurrentLine ? "The caret line's author shown after the line" : "The caret line's author hidden";
    }

    private void BlameLinesToggled(object? sender, PropertyChangedEventArgs e) => ApplyBlameLines(Documents);

    private void ShowBlameLinesInOpened(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null) ApplyBlameLines(e.NewItems.OfType<EditorViewModel>());
    }

    private void ApplyBlameLines(IEnumerable<EditorViewModel> documents)
    {
        if (_blameLines is not { } toggles) return;
        foreach (var document in documents)
        {
            document.ShowCurrentLineBlame = toggles.ShowCurrentLine;
            document.ShowBlameForEveryLine = toggles.ShowEveryLine;
        }
    }

    private IEnumerable<PaletteEntry> BlameLineCommands()
    {
        yield return Command("View", BlameLines.ShowEveryLine ? "Hide blame for every line" : "Show blame for every line", ToggleBlameForEveryLineCommand, icon: "Git",
            detail: "Author and date beside each run of lines from one commit, shaded by age, in any file in Git");
        yield return Command("View", BlameLines.ShowCurrentLine ? "Hide the current line's author" : "Show the current line's author", ToggleCurrentLineBlameCommand, icon: "Git",
            detail: "Who last changed the caret's line, when and why, after the line's end");
    }
}
