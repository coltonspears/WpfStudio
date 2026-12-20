using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Features.Designer;

/// <summary>What a split XAML tab needs from the one owner of all of them, <see cref="SplitDesignerCoordinator"/>.</summary>
public interface ISplitDesignerHost
{
    DesignerViewModel Designer { get; }

    EditorPreferences Preferences { get; }

    void SplitChanged(XamlSplitViewModel split);

    void LayoutChanged(XamlSplitViewModel split);

    void ShownChanged(XamlSplitViewModel split);

    void ProjectContextChanged(XamlSplitViewModel split);

    void ShowPreviewHere(XamlSplitViewModel split);

    Task OpenDesignerAsync(XamlSplitViewModel split);
}

/// <summary>
/// One XAML tab's split: whether its markup shares the tab with the live preview, and how the two sides are arranged.
/// The tab does not own a preview. The one designer serves the split that is on screen and active
/// (<see cref="IsLive"/>); every other split shows a quiet placeholder and holds nothing.
/// </summary>
public sealed partial class XamlSplitViewModel : ObservableObject
{
    private readonly ISplitDesignerHost _host;
    private readonly HashSet<object> _shownBy = [];
    private bool _applying;

    public XamlSplitViewModel(EditorViewModel editor, ISplitDesignerHost host)
    {
        Editor = editor;
        _host = host;
        editor.PropertyChanged += EditorChanged;
    }

    public EditorViewModel Editor { get; }

    public string Path => Editor.State.Path;

    public DesignerViewModel Designer => _host.Designer;

    /// <summary>Where "Split every XAML file" is kept, with the other editor settings.</summary>
    public EditorPreferences Preferences => _host.Preferences;

    /// <summary>A XAML file of a project in the workspace; loose and generated files have no preview to show beside them.</summary>
    public bool CanSplit => Editor.IsXaml && Editor.HasXamlProjects && !Editor.IsReadOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSplit))]
    public partial bool IsSplit { get; set; }

    public bool ShowsSplit => IsSplit && CanSplit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStacked))]
    [NotifyPropertyChangedFor(nameof(IsSideBySide))]
    [NotifyPropertyChangedFor(nameof(PreviewFirst))]
    [NotifyPropertyChangedFor(nameof(IsMarkupCollapsed))]
    [NotifyPropertyChangedFor(nameof(IsPreviewCollapsed))]
    [NotifyPropertyChangedFor(nameof(OrientationIcon))]
    [NotifyPropertyChangedFor(nameof(OrientationToolTip))]
    public partial SplitLayout Layout { get; set; } = SplitLayout.Default;

    public bool IsStacked => Layout.Orientation == SplitOrientation.Stacked;

    public bool IsSideBySide => !IsStacked;

    public bool PreviewFirst => Layout.PreviewFirst;

    public bool IsMarkupCollapsed => Layout.Collapsed == SplitSide.Markup;

    public bool IsPreviewCollapsed => Layout.Collapsed == SplitSide.Preview;

    /// <summary>The toggle shows the arrangement it switches to.</summary>
    public string OrientationIcon => IsStacked ? "SplitView" : "Panel";

    public string OrientationToolTip => IsStacked
        ? "Place the XAML and the preview side by side"
        : "Stack the XAML above the preview";

    /// <summary>The designer serves this split now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveDesigner))]
    [NotifyPropertyChangedFor(nameof(HasLiveDesigner))]
    [NotifyPropertyChangedFor(nameof(PlaceholderTitle))]
    [NotifyPropertyChangedFor(nameof(PlaceholderText))]
    [NotifyPropertyChangedFor(nameof(CanShowPreviewHere))]
    public partial bool IsLive { get; internal set; }

    /// <summary>Why a live split shows no preview yet, such as a XAML project context to choose first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaceholderText))]
    public partial string Note { get; internal set; } = "";

    /// <summary>The designer, while it serves this split and previews this file; null otherwise, so a paused split binds to nothing.</summary>
    public DesignerViewModel? LiveDesigner => IsLive && string.Equals(Designer.SourcePath, Path, StringComparison.OrdinalIgnoreCase)
        ? Designer
        : null;

    public bool HasLiveDesigner => LiveDesigner is not null;

    public bool CanShowPreviewHere => !IsLive;

    public string PlaceholderTitle => IsLive ? "Starting the preview…" : "Preview paused";

    public string PlaceholderText => IsLive
        ? Note.Length > 0
            ? Note
            : "The isolated WPF host is opening this view."
        : "Another split tab shows the preview. Choose Show the preview here, or select this tab.";

    /// <summary>The preview side is on screen in at least one view of this tab.</summary>
    public bool IsShown => _shownBy.Count > 0;

    /// <summary>
    /// A view of this tab reports whether its preview side is on screen. Views are counted, since a docking change can
    /// build the new view before the old one goes.
    /// </summary>
    public void SetShown(object view, bool shown)
    {
        bool before = IsShown;
        if (shown)
        {
            _shownBy.Add(view);
        }
        else
        {
            _shownBy.Remove(view);
        }

        if (before != IsShown)
        {
            _host.ShownChanged(this);
        }
    }

    /// <summary>Applies a remembered state without recording it again.</summary>
    internal void Apply(SplitDocumentState state)
    {
        _applying = true;
        try
        {
            Layout = state.Layout.Normalize();
            IsSplit = state.IsSplit;
        }
        finally
        {
            _applying = false;
        }
    }

    internal void Detach()
    {
        Editor.PropertyChanged -= EditorChanged;
        _shownBy.Clear();
    }

    /// <summary>A splitter drag ended with the markup at this share of the space.</summary>
    public void SetRatio(double ratio)
    {
        Layout = (Layout with { Ratio = ratio }).Normalize();
    }

    partial void OnIsSplitChanged(bool value)
    {
        if (!_applying)
        {
            _host.SplitChanged(this);
        }
    }

    partial void OnLayoutChanged(SplitLayout value)
    {
        if (!_applying)
        {
            _host.LayoutChanged(this);
        }
    }

    /// <summary>The designer moved to or from this file.</summary>
    internal void NotifyDesignerSource()
    {
        OnPropertyChanged(nameof(LiveDesigner));
        OnPropertyChanged(nameof(HasLiveDesigner));
    }

    private void EditorChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(EditorViewModel.HasXamlProjects))
        {
            OnPropertyChanged(nameof(CanSplit));
            OnPropertyChanged(nameof(ShowsSplit));
            _host.ShownChanged(this);
        }
        else if (args.PropertyName == nameof(EditorViewModel.XamlProjectPath))
        {
            _host.ProjectContextChanged(this);
        }
    }

    [RelayCommand]
    private void ToggleSplit()
    {
        IsSplit = !IsSplit;
    }

    [RelayCommand]
    private void CloseSplit()
    {
        IsSplit = false;
    }

    [RelayCommand]
    private void ToggleOrientation()
    {
        Layout = Layout with { Orientation = IsStacked ? SplitOrientation.SideBySide : SplitOrientation.Stacked };
    }

    [RelayCommand]
    private void SideBySide()
    {
        Layout = Layout with { Orientation = SplitOrientation.SideBySide };
    }

    [RelayCommand]
    private void Stacked()
    {
        Layout = Layout with { Orientation = SplitOrientation.Stacked };
    }

    [RelayCommand]
    private void Swap()
    {
        Layout = Layout with { PreviewFirst = !PreviewFirst };
    }

    [RelayCommand]
    private void CollapseMarkup()
    {
        Layout = Layout with { Collapsed = IsMarkupCollapsed ? SplitSide.None : SplitSide.Markup };
    }

    [RelayCommand]
    private void CollapsePreview()
    {
        Layout = Layout with { Collapsed = IsPreviewCollapsed ? SplitSide.None : SplitSide.Preview };
    }

    [RelayCommand]
    private void ShowBoth()
    {
        Layout = Layout with { Collapsed = SplitSide.None };
    }

    [RelayCommand]
    private void ShowPreviewHere()
    {
        _host.ShowPreviewHere(this);
    }

    [RelayCommand]
    private Task OpenDesignerAsync() => _host.OpenDesignerAsync(this);
}
