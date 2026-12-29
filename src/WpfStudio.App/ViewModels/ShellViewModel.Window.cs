using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.ViewModels;

/// <summary>Room for the editor, and small steps in it.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The window covers its screen, taskbar included. The window sets it back when it is restored in another way.</summary>
    [ObservableProperty]
    public partial bool IsFullScreen { get; set; }

    /// <summary>Asks the docking area to put the tool panes away, or to bring back those it put away.</summary>
    public event Action? ToolPanesToggleRequested;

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

    private Task GoToMemberAsync(bool forward) => GuardAsync(async () =>
    {
        if (ActiveDocument is not { } document) return;
        if (!await document.GoToMemberAsync(forward)) Status = forward ? "There is no member below" : "There is no member above";
    });
}
