namespace WpfStudio.App.Features.WindowLayouts;

/// <summary>
/// The docking window as the named layouts see it: the arrangement it can give and take, serialised as the saved layout is
/// (the main window's docking behaviour implements it, so there is one serialisation for both).
/// </summary>
public interface IWindowLayoutSurface
{
    /// <summary>The arrangement the window started with, which Reset to default layout gives; null before the window has one.</summary>
    string? DefaultLayout { get; }
    /// <summary>The arrangement now, documents included; null before the window has one.</summary>
    string? CaptureLayout();
    /// <summary>Arranges the window as given. Panes keep their views and their state; the keyboard stays where it was when that place is still shown. False when it could not be applied, with the reason in the status bar.</summary>
    bool ApplyLayout(string layout);
}
