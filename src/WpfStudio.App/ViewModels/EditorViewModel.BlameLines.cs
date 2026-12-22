using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Blame for every line of any text file: the note after the caret's line and the blame margin. They read the same
/// <see cref="Blame"/> as the Git history above C# members, so one Git run serves all three.
/// </summary>
public sealed partial class EditorViewModel
{
    // Editors on screen showing this file's blame. A tab in the background does not run Git for a note nobody sees.
    private int _blameLineViews;

    /// <summary>The author, age and subject of the caret line's last commit, after the line's end. On unless turned off.</summary>
    [ObservableProperty]
    public partial bool ShowCurrentLineBlame { get; set; } = true;

    /// <summary>The blame margin left of the line numbers: author and date per run of lines from one commit.</summary>
    [ObservableProperty]
    public partial bool ShowBlameForEveryLine { get; set; }

    partial void OnShowCurrentLineBlameChanged(bool value) => BlameNeedChanged();
    partial void OnShowBlameForEveryLineChanged(bool value) => BlameNeedChanged();

    /// <summary>Whether anything shown needs blame: the history above C# members, or a note or margin on screen.</summary>
    private bool WantsBlame => (ShowInlineBlame && IsCSharp) || ((ShowCurrentLineBlame || ShowBlameForEveryLine) && _blameLineViews > 0);

    /// <summary>An editor started showing this file's line blame; blame runs if it is not current.</summary>
    internal void AttachBlameLineView()
    {
        _blameLineViews++;
        BlameNeedChanged();
    }

    internal void DetachBlameLineView()
    {
        if (_blameLineViews > 0) _blameLineViews--;
    }

    // Turning a view on runs blame once if it is missing; turning the last one off drops it. Blame already current is kept.
    private void BlameNeedChanged()
    {
        if (_disposed) return;
        if (!WantsBlame || BlameVersion != State.Version) ScheduleBlame();
    }
}
