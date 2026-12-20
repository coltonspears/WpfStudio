using System.ComponentModel;
using System.IO;
using WpfStudio.App.Features.Testing;
using WpfStudio.App.Features.WindowLayouts;
using WpfStudio.Core.Layout;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.App.ViewModels;

/// <summary>Named window layouts: saved, applied from the View menu and the palette, and switched by the layout rules.</summary>
public sealed partial class ShellViewModel
{
    private WindowLayoutsViewModel? _windowLayouts;

    /// <summary>
    /// Made when the window or the View menu first asks for it. Making it only listens for debugging, test runs and the active
    /// file; the layouts and rules are read when one of them is needed.
    /// </summary>
    public WindowLayoutsViewModel WindowLayouts => _windowLayouts ??= CreateWindowLayouts();

    private WindowLayoutsViewModel CreateWindowLayouts()
    {
        var layouts = new WindowLayoutsViewModel(this, new WindowLayoutStore(Path.Combine(DataFolder, "window-layouts")));
        // The debugger and the test runner may report from another thread; the situation is read on the UI thread when the post runs.
        Debugger.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DebuggerViewModel.IsActive)) _dispatcher.Post(UpdateWindowLayoutSituation);
        };
        Tests.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TestsViewModel.IsRunning)) _dispatcher.Post(UpdateWindowLayoutSituation);
        };
        PropertyChanged += WindowLayoutShellChanged;
        // The window restores the saved layout after the session's tabs open: whatever a rule showed before that is gone.
        LayoutRestoreRequested += layouts.ArrangementReplaced;
        // The designer's native preview would cover the overlay, as it would the other forms.
        layouts.Dialog.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(WindowLayoutDialogViewModel.IsOpen)) return;
            if (layouts.Dialog.IsOpen) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
        };
        // The other overlays decide the flag among themselves, so while this one is open it is held on whatever they decide.
        Designer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Designer.IsOverlayOpen) && layouts.Dialog.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        return layouts;
    }

    private void WindowLayoutShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        // Posted: the active tab changes inside the docking window's own activation, which must finish before a layout replaces it.
        if (args.PropertyName == nameof(ActiveDocument)) _dispatcher.Post(UpdateWindowLayoutSituation);
    }

    private void UpdateWindowLayoutSituation()
    {
        if (_disposed) return;
        _windowLayouts?.SetSituation(new(Debugger.IsActive, Tests.IsRunning, ActiveDocument?.IsXaml == true));
    }

    /// <summary>The palette's layout commands: save as, one per layout (the first nine numbered as in the menu), and manage.</summary>
    private IEnumerable<PaletteEntry> WindowLayoutCommands()
    {
        WindowLayouts.EnsureLoaded();
        yield return Command("View", "Save layout as…", WindowLayouts.SaveAsCommand, icon: "Sidebar", detail: "Keep the current arrangement of panes under a name");
        foreach (var layout in WindowLayouts.Layouts.ToArray())
            yield return Command("View", layout.PaletteLabel, WindowLayouts.ApplyCommand, layout.Name, icon: "Sidebar");
        yield return Command("View", "Manage layouts…", WindowLayouts.ManageCommand, icon: "Sidebar", detail: "Rename, delete or reorder saved layouts");
    }
}
