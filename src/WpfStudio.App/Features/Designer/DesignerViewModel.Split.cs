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

    private void NotifyInteractionHosts()
    {
        if (!IsInteracting) InteractsInSplit = false;
        OnPropertyChanged(nameof(IsInteractingInDesigner)); OnPropertyChanged(nameof(IsInteractingInSplit));
    }
}
