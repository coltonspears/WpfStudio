using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.BindingBuilder;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.ViewModels;

/// <summary>Edit binding (WPF menu): the shell as the host of the binding builder for the attribute at the caret.</summary>
public sealed partial class ShellViewModel : IBindingBuilderHost
{
    /// <summary>Made on first use: nothing of the binding builder runs at startup.</summary>
    public BindingBuilderViewModel BindingBuilder => field ??= CreateBindingBuilder();

    private BindingBuilderViewModel CreateBindingBuilder()
    {
        var form = new BindingBuilderViewModel(this);
        // While the form is open the designer's native preview stays hidden, whatever the other overlays decide among themselves.
        Designer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Designer.IsOverlayOpen) && form.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        return form;
    }

    /// <summary>WPF › Edit binding…: a form for the binding of the attribute at the caret of the current XAML file.</summary>
    [RelayCommand]
    private Task EditBindingAsync() => GuardAsync(() => BindingBuilder.OpenAsync());

    EditorViewModel? IBindingBuilderHost.BindingBuilderEditor => CurrentEditor;
    bool IBindingBuilderHost.IsOpenDocument(EditorViewModel editor) => !_disposed && Documents.Contains(editor);
    WpfIndexSnapshot? IBindingBuilderHost.WpfIndex => _xaml.Index;
    void IBindingBuilderHost.ShowStatus(string status) => Status = status;
    void IBindingBuilderHost.ReportFault(Exception fault) => ReportBackgroundFault(fault);

    void IBindingBuilderHost.BindingBuilderOverlayChanged()
    {
        if (BindingBuilder.IsOpen) BindingBuilderOverlayHost.Show(BindingBuilder);
        UpdateDesignerOverlay();
        if (BindingBuilder.IsOpen) Designer.IsOverlayOpen = true;
    }
}
