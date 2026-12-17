using WpfStudio.Core.Wpf;

namespace WpfStudio.App.ViewModels;

/// <summary>The New WPF item form's check of the name, shown while it is typed instead of only when files are previewed.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Why the typed name cannot name the item; null when it can.</summary>
    public string? ScaffoldNameProblem => ScaffoldingService.NameProblem(ScaffoldName);

    partial void OnScaffoldNameChanged(string value) => OnPropertyChanged(nameof(ScaffoldNameProblem));
}
