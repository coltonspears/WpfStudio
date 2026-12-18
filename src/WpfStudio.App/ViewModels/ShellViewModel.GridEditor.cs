using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.GridEditor;

namespace WpfStudio.App.ViewModels;

/// <summary>Edit grid rows and columns: the shell as the host of the grid editor, and its command.</summary>
public sealed partial class ShellViewModel : IGridEditorHost
{
    private AsyncRelayCommand? _openGridEditor;
    private bool _gridEditorEnabled, _gridEditorHoldsOverlay;

    /// <summary>Made on first use. The menu item's overlay host binds it, which costs an empty view model; the form is built when it first opens.</summary>
    public GridEditorViewModel GridEditor => field ??= new(this);

    /// <summary>WPF › Edit grid rows and columns…: the rows and columns of the Grid around the caret. Enabled while the current editor is a XAML file.</summary>
    public IAsyncRelayCommand OpenGridEditorCommand => _openGridEditor ??= CreateOpenGridEditor();

    private AsyncRelayCommand CreateOpenGridEditor()
    {
        var command = new AsyncRelayCommand(() => GuardAsync(() => GridEditor.OpenAsync(CurrentEditor)), () => CurrentEditor?.IsXaml == true);
        _gridEditorEnabled = CurrentEditor?.IsXaml == true;
        PropertyChanged += FollowActiveForGridEditor;
        return command;
    }

    private void FollowActiveForGridEditor(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ActiveDocument)) return;
        var enabled = CurrentEditor?.IsXaml == true;
        if (enabled == _gridEditorEnabled) return;
        _gridEditorEnabled = enabled;
        _openGridEditor?.NotifyCanExecuteChanged();
    }

    EditorViewModel? IGridEditorHost.GridEditorEditor => CurrentEditor;
    bool IGridEditorHost.IsOpenDocument(EditorViewModel editor) => !_disposed && Documents.Contains(editor);
    void IGridEditorHost.ShowStatus(string status) => Status = status;
    void IGridEditorHost.ReportFault(Exception fault) => ReportBackgroundFault(fault);

    void IGridEditorHost.GridEditorOverlayChanged()
    {
        if (!_gridEditorHoldsOverlay)
        {
            // Window shortcuts still work while the form has the focus, so the palette or Settings can open and close over it; the other
            // overlays decide the flag among themselves, and while this one is open it is held on whatever they decide.
            _gridEditorHoldsOverlay = true;
            Designer.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Designer.IsOverlayOpen) && GridEditor.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
            };
        }
        UpdateDesignerOverlay();
        if (GridEditor.IsOpen) Designer.IsOverlayOpen = true;
    }
}
