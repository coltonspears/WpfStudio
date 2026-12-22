using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.SvgImport;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Import SVG as XAML (WPF › Assets). The importer is built the first time it opens, so it costs nothing at startup.
/// </summary>
public sealed partial class ShellViewModel : ISvgImportHost
{
    public SvgImportViewModel SvgImport => field ??= new(this, _files, _clipboard, _dispatcher);

    [RelayCommand]
    private void ImportSvg() => SvgImport.Open();

    void ISvgImportHost.ShowStatus(string status) => Status = status;

    void ISvgImportHost.SvgImportOverlayChanged(bool isOpen)
    {
        // The designer's native preview draws over WPF content, so it steps aside while the overlay is open.
        if (isOpen) Designer.IsOverlayOpen = true;
        else UpdateDesignerOverlay();
    }
}
