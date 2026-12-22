using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.App.ViewModels;

public sealed partial class EditorViewModel
{
    /// <summary>The bookmarked lines of this file, in order, for the margin and the bar beside the scroll bar. The shell sets them.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<int> BookmarkLines { get; set; } = [];
}
