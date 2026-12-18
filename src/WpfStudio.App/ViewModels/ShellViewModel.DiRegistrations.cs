using WpfStudio.App.Features.DiRegistrations;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Code > Service registrations…: the solution's dependency-injection wiring as the language worker reads it. The overlay's view
/// model is made the first time something asks for it, and the worker is asked only when the overlay opens or is refreshed.
/// </summary>
public sealed partial class ShellViewModel : IDiRegistrationsHost
{
    public DiRegistrationsViewModel DiRegistrations => field ??= new(this);

    string? IDiRegistrationsHost.WorkspacePath => Workspace?.Path;
    Task<DiRegistrationReport> IDiRegistrationsHost.FindDiRegistrationsAsync(DiRegistrationRequest request, CancellationToken token) => _workspace.FindDiRegistrationsAsync(request, token);
    Task IDiRegistrationsHost.NavigateAsync(string path, int line, int column) => NavigateAsync(path, line, column);
    bool IDiRegistrationsHost.CopyText(string text) => _clipboard.TrySetText(text);
    void IDiRegistrationsHost.ShowStatus(string status) => Status = status;

    void IDiRegistrationsHost.DiRegistrationsOverlayChanged()
    {
        UpdateDesignerOverlay();
        if (DiRegistrations.IsOpen) Designer.IsOverlayOpen = true;
    }
}
