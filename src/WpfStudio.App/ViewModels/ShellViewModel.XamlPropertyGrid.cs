using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.XamlPropertyGrid;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.ViewModels;

/// <summary>Element properties (F4): the shell as the host of the property editor for the XAML element at the caret.</summary>
public sealed partial class ShellViewModel : IXamlPropertyGridHost
{
    /// <summary>Made on first use: nothing of the property editor runs at startup.</summary>
    public XamlPropertyGridViewModel XamlPropertyGrid => field ??= new(this, new XamlPropertyGridSchema(), Editor.Fonts);

    /// <summary>WPF › Element properties… (F4): edits the properties of the element at the caret of the current XAML file.</summary>
    [RelayCommand]
    private Task OpenXamlPropertyGridAsync() => GuardAsync(() => XamlPropertyGrid.OpenAsync());

    EditorViewModel? IXamlPropertyGridHost.XamlPropertyGridEditor => CurrentEditor;
    bool IXamlPropertyGridHost.IsOpenDocument(EditorViewModel editor) => !_disposed && Documents.Contains(editor);
    WpfIndexSnapshot? IXamlPropertyGridHost.WpfIndex => _xaml.Index;
    void IXamlPropertyGridHost.ShowStatus(string status) => Status = status;
    void IXamlPropertyGridHost.ReportFault(Exception fault) => ReportBackgroundFault(fault);

    void IXamlPropertyGridHost.XamlPropertyGridOverlayChanged()
    {
        UpdateDesignerOverlay();
        if (XamlPropertyGrid.IsOpen) Designer.IsOverlayOpen = true;
    }
}
