using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Features.Designer;

namespace WpfStudio.App.ViewModels;

public sealed partial class EditorViewModel
{
    /// <summary>The XAML tab's split with its live preview; null for every other kind of file, which has nothing to split.</summary>
    [ObservableProperty]
    public partial XamlSplitViewModel? Split { get; internal set; }
}
