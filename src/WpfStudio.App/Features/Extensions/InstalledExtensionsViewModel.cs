using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Contracts;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// The extensions on this computer.
/// </summary>
public sealed partial class InstalledExtensionsViewModel : ObservableRecipient, IRecipient<ExtensionsChangedMessage>
{
    private readonly IExtensionStore _store;
    private readonly IExtensionInstaller _installer;
    private readonly IExtensionPictures _pictures;
    private readonly IFileDialogService _files;

    /// <summary>
    /// Creates the list.
    /// </summary>
    public InstalledExtensionsViewModel(
        IExtensionStore store,
        IExtensionInstaller installer,
        IExtensionPictures pictures,
        IFileDialogService files,
        IMessenger messenger)
        : base(messenger)
    {
        _store = store;
        _installer = installer;
        _pictures = pictures;
        _files = files;
        IsActive = true;
    }

    /// <summary>
    /// The extensions, by name.
    /// </summary>
    public ObservableCollection<InstalledExtensionViewModel> Items { get; } = [];

    /// <summary>
    /// What went wrong last.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    // It takes no token, because the command would use it to stop a run that still reads rows, and those would stay unread.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync()
    {
        Fill();
        try
        {
            foreach (var item in Items.ToList())
            {
                await item.InitializeAsync();
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = error.Message;
        }
    }

    [RelayCommand]
    private async Task InstallFileAsync()
    {
        Status = "";
        try
        {
            if (await _files.OpenFileAsync("Install an extension", "Visual Studio extensions (*.vsix)|*.vsix") is { } file)
            {
                Messenger.Send(new PackageReviewMessage(await _installer.OpenAsync(file)));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = error.Message;
        }
    }

    /// <inheritdoc/>
    public void Receive(ExtensionsChangedMessage message) => RefreshCommand.Execute(null);

    private void Fill()
    {
        // A row stays as long as its extension does, because it knows how the extension was when WpfStudio started.
        var known = Items.ToDictionary(item => item.Extension.Folder);
        Items.Clear();
        foreach (var extension in _store.Extensions)
        {
            Items.Add(known.GetValueOrDefault(extension.Folder) ?? new InstalledExtensionViewModel(extension, _store, _installer, _pictures, Messenger));
        }
    }
}
