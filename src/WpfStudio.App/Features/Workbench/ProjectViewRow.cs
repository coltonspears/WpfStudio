using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// A project in the list that chooses which ones Solution Explorer shows. It keeps no state of its own: it reads the
/// explorer's view, and asks the explorer for a change, which the explorer may refuse.
/// </summary>
public sealed class ProjectViewRow(string name, string path, string folder, bool isLoaded, SolutionExplorerViewModel explorer) : ObservableObject
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    /// <summary>The project's folder relative to the solution's, to tell apart projects of the same name.</summary>
    public string Folder { get; } = folder;
    public bool IsLoaded { get; } = isLoaded;

    public bool IsShown
    {
        get => explorer.IsProjectShown(Path);
        set
        {
            explorer.SetProjectShown(Path, value);
            // After a refusal the box still shows the click, so it is told to read the value again.
            Refresh();
        }
    }

    public bool IsPinned
    {
        get => explorer.ProjectView.IsPinned(Path);
        set
        {
            explorer.SetProjectPinned(Path, value);
            Refresh();
        }
    }

    public string PinToolTip => IsPinned ? $"Unpin {Name}" : $"Pin {Name} to the top";

    /// <summary>Says that the explorer's view changed.</summary>
    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsShown));
        OnPropertyChanged(nameof(IsPinned));
        OnPropertyChanged(nameof(PinToolTip));
    }
}
