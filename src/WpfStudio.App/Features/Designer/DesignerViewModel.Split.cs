using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.Features.Designer;

/// <summary>
/// The designer serves a split XAML tab as well as its own pane. Interaction attaches a native child to one view only,
/// so the view that asked for it shows it; the other keeps its last frame.
/// </summary>
public sealed partial class DesignerViewModel
{
    /// <summary>The running interaction was started from a split tab's preview, which hosts its native child.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsInteractingInDesigner), nameof(IsInteractingInSplit))]
    public partial bool InteractsInSplit { get; private set; }
    public bool IsInteractingInDesigner => IsInteracting && !InteractsInSplit;
    public bool IsInteractingInSplit => IsInteracting && InteractsInSplit;

    [RelayCommand(CanExecute = nameof(CanEnterInteraction))]
    private void EnterSplitInteraction()
    {
        InteractsInSplit = true;
        EnterInteraction();
        if (!IsInteracting) InteractsInSplit = false;
    }

    /// <summary>
    /// Lets go of a file a split previewed once no split shows it: edits to it no longer render and a render under
    /// way is cancelled. The preview process stays, so showing the split again only renders.
    /// </summary>
    internal void ReleaseSplitSource()
    {
        if (_document is null) return;
        _document.ContentChanged -= ContentChanged;
        _document = null; OnPropertyChanged(nameof(SourcePath));
        Scenarios.Reset();
        DocumentName = "Open a XAML document and choose Preview";
        Invalidate(); IsBusy = false;
        ClearCanvas();
        Status = "The split's preview is hidden. Show it again to resume.";
    }

    private void NotifyInteractionHosts()
    {
        if (!IsInteracting) InteractsInSplit = false;
        OnPropertyChanged(nameof(IsInteractingInDesigner)); OnPropertyChanged(nameof(IsInteractingInSplit));
    }
}
