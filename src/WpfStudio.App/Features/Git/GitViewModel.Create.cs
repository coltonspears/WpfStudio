using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.Features.Git;

/// <summary>Making a repository of a workspace that is in none.</summary>
public sealed partial class GitViewModel
{
    /// <summary>The workspace's folder while Git could make it a repository.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersRepository))]
    [NotifyCanExecuteChangedFor(nameof(CreateRepositoryCommand))]
    public partial string? InitializableFolder { get; private set; }

    public bool OffersRepository => InitializableFolder is not null;

    private bool CanCreateRepository() => CanRefresh() && OffersRepository;

    /// <summary>Runs git init in the workspace's folder and adds a .gitignore for .NET when there is none. Nothing is committed.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCreateRepository))]
    private Task CreateRepositoryAsync(CancellationToken cancel) => RunAsync("Create repository", async token =>
    {
        if (InitializableFolder is not { } folder) return;
        await _service.InitializeAsync(folder, token);
        await RefreshCoreAsync(token);
    }, cancel);
}
