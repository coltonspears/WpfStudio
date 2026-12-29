using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;

namespace WpfStudio.App.ViewModels;

/// <summary>Room for the editor, and small steps in it.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The window covers its screen, taskbar included. The window sets it back when it is restored in another way.</summary>
    [ObservableProperty]
    public partial bool IsFullScreen { get; set; }

    /// <summary>A build is going on, or a test run with the build before it. Unlike <see cref="IsBusy"/> not while the program that was built runs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskbarState))]
    private partial bool IsBuilding { get; set; }

    /// <summary>The build that ended last failed, and no other has been started since.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskbarState))]
    private partial bool LastBuildFailed { get; set; }

    /// <summary>What the window's taskbar button shows of the build.</summary>
    public TaskbarState TaskbarState => IsBuilding ? TaskbarState.Working : LastBuildFailed ? TaskbarState.Failed : TaskbarState.None;

    void IBuildAndLaunchHost.BuildStarted()
    {
        IsBuilding = true;
        LastBuildFailed = false;
    }

    void IBuildAndLaunchHost.BuildFailed() => LastBuildFailed = true;

    /// <summary>Asks the docking area to put the tool panes away, or to bring back those it put away.</summary>
    public event Action? ToolPanesToggleRequested;

    /// <summary>Asks the docking area to give the tool pane in use most of the window, or its own size back.</summary>
    public event Action? PaneRoomToggleRequested;

    [RelayCommand]
    private void TogglePaneRoom() => PaneRoomToggleRequested?.Invoke();

    [RelayCommand]
    private void ToggleFullScreen() => IsFullScreen = !IsFullScreen;

    [RelayCommand]
    private void ToggleToolPanes() => ToolPanesToggleRequested?.Invoke();

    [RelayCommand(CanExecute = nameof(CanSaveActiveDocument))]
    private Task SaveAsIsAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is { } document) await DocumentSessions.SaveDocumentAsync(document, asIs: true);
    });

    [RelayCommand]
    private Task NextMemberAsync() => GoToMemberAsync(forward: true);

    [RelayCommand]
    private Task PreviousMemberAsync() => GoToMemberAsync(forward: false);

    [RelayCommand]
    private void NextChange() => GoToChange(forward: true);

    [RelayCommand]
    private void PreviousChange() => GoToChange(forward: false);

    private void GoToChange(bool forward)
    {
        if (ActiveDocument is not { } document) return;
        if (document.GitBase is null) Status = "This file is not in a Git repository, or its last commit has not been read yet";
        else if (!document.GoToChange(forward)) Status = document.LineChanges.Count == 0 ? "Nothing in this file has changed since the last commit" : forward ? "There is no change below" : "There is no change above";
    }

    private Task GoToMemberAsync(bool forward) => GuardAsync(async () =>
    {
        if (ActiveDocument is not { } document) return;
        if (!await document.GoToMemberAsync(forward)) Status = forward ? "There is no member below" : "There is no member above";
    });
}
