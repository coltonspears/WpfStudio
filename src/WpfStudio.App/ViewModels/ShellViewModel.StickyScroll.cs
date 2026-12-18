using WpfStudio.App.Services;

namespace WpfStudio.App.ViewModels;

/// <summary>Sticky scroll's settings, for the View menu, the palette and the Text editor settings page.</summary>
public sealed partial class ShellViewModel
{
    private StickyScrollPreferences? _stickyScroll;

    /// <summary>The one instance every editor follows; the first to ask gives it its file, which is then read off the UI thread.</summary>
    public StickyScrollPreferences StickyScroll => _stickyScroll ??= OpenStickyScroll();

    private StickyScrollPreferences OpenStickyScroll()
    {
        var preferences = StickyScrollPreferences.Open(Editor, _paths.DataDirectory, _dispatcher);
        preferences.Fault ??= ReportBackgroundFault;
        return preferences;
    }
}
