using WpfStudio.Core.Wpf;

namespace WpfStudio.App.ViewModels;

/// <summary>What the XAML editor's colour swatches and colour picker need from the model.</summary>
public sealed partial class EditorViewModel
{
    /// <summary>The WPF index XAML completion reads, which knows the project's resources; null until it is first built.</summary>
    internal WpfIndexSnapshot? XamlColourIndex => _xaml.Index;

    /// <summary>Asks the editor to open the colour picker for the colour value at the caret.</summary>
    public event Action? XamlColourPickRequested;

    /// <summary>False when no editor shows this file, so the caller can say that nothing will open.</summary>
    public bool RequestXamlColourPick()
    {
        if (!IsXaml || XamlColourPickRequested is not { } handler) return false;
        handler();
        return true;
    }
}
