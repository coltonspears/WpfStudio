using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.Features.Designer;

/// <summary>Opens a view in a window of its own, for the designer that shows it.</summary>
public interface IDesignerShowcaseHost
{
    Task OpenShowcaseAsync(string viewPath);
}

public sealed partial class DesignerViewModel
{
    /// <summary>Shows the view live in a window of its own, with pictures, recordings and usage videos.</summary>
    [RelayCommand]
    private Task PopOutAsync() => _document is { } document && _sourceHost is IDesignerShowcaseHost host ? host.OpenShowcaseAsync(document.Path) : Task.CompletedTask;
}
