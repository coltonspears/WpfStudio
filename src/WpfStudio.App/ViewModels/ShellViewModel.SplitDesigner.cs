using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Designer;
using WpfStudio.Core;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// XAML tabs split with their live preview: View › Split XAML and preview (Shift+F7) and the Split chip in a XAML
/// editor's context bar. <see cref="SplitDesignerCoordinator"/> decides which split the one designer serves.
/// </summary>
public sealed partial class ShellViewModel : ISplitDesignerShell
{
    private SplitDesignerCoordinator? _splitViews;
    private bool _previewOpenedForSplit;

    /// <summary>The split tabs, remembered per workspace in the profile's <c>split-views</c> folder.</summary>
    public SplitDesignerCoordinator SplitViews => _splitViews ??= new(this, new WorkspaceStateStore<SplitDocumentState>("split-views", _paths.DataDirectory));

    private void InitializeSplitDesigner()
    {
        Documents.CollectionChanged += (_, _) => SplitViews.Synchronize(Documents);
        PropertyChanged += SplitShellChanged;
    }

    private void SplitShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ActiveDocument)) SplitViews.ActiveDocumentChanged();
        else if (args.PropertyName == nameof(Workspace)) SplitViews.WorkspaceChanged(Workspace?.Path);
    }

    /// <summary>Shows or hides the active XAML file's preview beside its markup.</summary>
    [RelayCommand]
    private void ToggleSplit()
    {
        if (ActiveDocument?.Split is not { } split)
        {
            Status = "Split works on XAML files. Open a view, window or user control first.";
            return;
        }
        if (!split.CanSplit)
        {
            Status = "Split works on XAML files in a project of the open workspace.";
            return;
        }
        split.IsSplit = !split.IsSplit;
    }

    Task<string?> ISplitDesignerShell.PreviewInSplitAsync(EditorViewModel editor, Func<bool> isWanted) => OpenDesignerForAsync(editor, showTool: false, isWanted);
    bool ISplitDesignerShell.SplitOwnsPreview => _previewOpenedForSplit;

    Task ISplitDesignerShell.OpenDesignerAsync(EditorViewModel editor) => GuardAsync(async () =>
    {
        if (await OpenDesignerForAsync(editor, showTool: true, () => true) is { } problem) Status = problem;
    });

    void ISplitDesignerShell.Post(Action action) => _dispatcher.Post(() =>
    {
        if (!_disposed) action();
    });

    Task ISplitDesignerShell.RunOnUiAsync(Action action) => _dispatcher.InvokeAsync(() =>
    {
        if (!_disposed) action();
    });

    void ISplitDesignerShell.ReportBackgroundFault(Exception fault) => ReportBackgroundFault(fault);
}
