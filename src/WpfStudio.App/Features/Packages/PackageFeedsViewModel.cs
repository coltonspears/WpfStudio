using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Core.Packages;

namespace WpfStudio.App.Features.Packages;

/// <summary>One configured source as the Package sources tab lists it.</summary>
public sealed record PackageFeedSourceRow(PackageFeedSource Source)
{
    public string Name => Source.Name;
    public string Address => Source.Address;
    public bool Enabled => Source.Enabled;
    public string StateText => Source.Enabled ? "Enabled" : "Disabled";
    public string FromText => Source.ConfigFile is { } file ? "From " + file : "From the SDK's own configuration";
    public string ToggleLabel => Source.Enabled ? "Disable" : "Enable";
}

/// <summary>
/// The Package sources tab: every source the SDK sees for the selected project, enable, disable, remove (asked first) and add, each through
/// <c>dotnet nuget … source</c> so NuGet writes its own config files. A password typed for a new source goes to <c>dotnet nuget add
/// source</c> only: it is held in a private field until then, never in a property, a status, the package output or a settings file.
/// Changes run as package operations, so they wait for Git and Git waits for them. Called on the UI thread.
/// </summary>
public sealed partial class PackageFeedsViewModel : ObservableObject
{
    private readonly INuGetPackageService _service;
    private readonly IUserDialogService _dialogs;
    private readonly IFileDialogService? _files;
    private readonly Func<string?> _directory;
    private readonly Func<string?> _solutionDirectory;
    private readonly Func<string, Func<CancellationToken, Task>, Task> _run;
    private readonly Func<Task<bool>> _saveBeforeChange;
    private readonly Func<IProgress<string>> _output;
    private readonly Func<CancellationToken, Task> _sourcesChanged;
    private readonly Func<Task> _afterChange;
    private readonly IMessenger _messenger;
    private string? _password;
    private string? _loadedFor;
    private bool _shown;
    private int _loadGeneration;

    /// <param name="directory">The folder whose nuget.config chain applies (the selected project's).</param>
    /// <param name="run">Runs a change as a package operation: busy, cancellable, one at a time.</param>
    /// <param name="sourcesChanged">Reads the pane's source dropdown again, inside the operation.</param>
    /// <param name="afterChange">Searches again once the operation is over.</param>
    public PackageFeedsViewModel(
        INuGetPackageService service,
        IUserDialogService dialogs,
        Func<string?> directory,
        Func<string?> solutionDirectory,
        Func<string, Func<CancellationToken, Task>, Task> run,
        Func<Task<bool>> saveBeforeChange,
        Func<IProgress<string>> output,
        Func<CancellationToken, Task> sourcesChanged,
        Func<Task> afterChange,
        IMessenger? messenger = null)
    {
        _service = service;
        _dialogs = dialogs;
        _files = dialogs as IFileDialogService;
        _directory = directory;
        _solutionDirectory = solutionDirectory;
        _run = run;
        _saveBeforeChange = saveBeforeChange;
        _output = output;
        _sourcesChanged = sourcesChanged;
        _afterChange = afterChange;
        _messenger = messenger ?? new WeakReferenceMessenger();
    }

    internal IMessenger Messenger => _messenger;

    public ObservableCollection<PackageFeedSourceRow> Sources { get; } = [];
    public ObservableCollection<PackageFeedTarget> Targets { get; } = [];

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "Open a project to see its package sources.";

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameProblem))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddressProblem))]
    [NotifyPropertyChangedFor(nameof(AddressWarning))]
    [NotifyPropertyChangedFor(nameof(CredentialProblem))]
    [NotifyPropertyChangedFor(nameof(AcceptsCredentials))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewAddress { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CredentialProblem))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewUserName { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial PackageFeedTarget? SelectedTarget { get; set; }

    /// <summary>Whether a password or token was typed; the value itself is never exposed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CredentialProblem))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial bool HasPassword { get; private set; }

    /// <summary>Said beside the name while it is typed (nothing while the box is still empty); null when it can be saved.</summary>
    public string? NameProblem => NewName.Length == 0 ? null : PackageFeedList.NameProblem(NewName, Sources.Select(row => row.Name));
    public string? AddressProblem => NewAddress.Length == 0 ? null : AddressCheck.Problem;
    public string? AddressWarning => NewAddress.Length == 0 ? null : AddressCheck.Warning;
    /// <summary>A folder source ignores the credential boxes (they are disabled for it), so they are only checked for an http(s) address.</summary>
    public string? CredentialProblem => AcceptsCredentials ? PackageFeedList.CredentialProblem(NewAddress, NewUserName, HasPassword) : null;
    /// <summary>Only an http(s) source takes a user name and password.</summary>
    public bool AcceptsCredentials => PackageFeedSearch.IsHttp(NewAddress.Trim());
    public bool CanBrowse => _files is not null;
    /// <summary>Checked once per change of the address, not once per question: a folder check touches the disk.</summary>
    private PackageFeedAddressCheck AddressCheck { get; set; } = PackageFeedList.CheckAddress("", _ => false);
    partial void OnNewAddressChanged(string value) => AddressCheck = PackageFeedList.CheckAddress(value, Directory.Exists);

    /// <summary>The password box hands its text here as it changes. Nothing else reads it but <see cref="AddCommand"/>.</summary>
    public void SetPassword(string? password)
    {
        _password = string.IsNullOrEmpty(password) ? null : password;
        HasPassword = _password is not null;
    }

    /// <summary>The tab was shown (true) or hidden; a shown tab reads the sources when it has not for this project yet.</summary>
    public void Shown(bool shown)
    {
        _shown = shown;
        if (shown && !string.Equals(_loadedFor, _directory(), StringComparison.OrdinalIgnoreCase)) LoadAsync().Forget();
    }

    /// <summary>The project or workspace changed: forget the list (and a typed password), and read it again if the tab is showing.</summary>
    public void Invalidate()
    {
        _loadedFor = null;
        _loadGeneration++;
        Sources.Clear();
        Targets.Clear();
        Problem = "";
        IsLoading = false;
        ClearPassword();
        Status = _directory() is null ? "Open a project to see its package sources." : "Package sources are read when this tab is shown.";
        if (_shown && _directory() is not null)
        {
            LoadAsync().Forget();
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>Reads the list. It does not make the pane busy (it changes nothing); a newer read replaces an older one.</summary>
    private async Task LoadAsync()
    {
        if (_directory() is not { } directory)
        {
            Invalidate();
            return;
        }
        var generation = ++_loadGeneration;
        IsLoading = true;
        Status = "Reading package sources…";
        try
        {
            var list = await _service.ListFeedSourcesAsync(directory, _solutionDirectory(), CancellationToken.None);
            if (generation != _loadGeneration)
            {
                return;
            }
            Apply(list, directory);
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                Problem = "The sources could not be read: " + ex.Message;
                Status = "";
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                IsLoading = false;
            }
        }
    }

    private void Apply(PackageFeedSourceList list, string directory)
    {
        var target = SelectedTarget?.Path;
        Sources.Clear();
        foreach (var source in list.Sources)
        {
            Sources.Add(new(source));
        }
        Targets.Clear();
        foreach (var item in list.Targets)
        {
            Targets.Add(item);
        }
        SelectedTarget = Targets.FirstOrDefault(item => item.Path.Equals(target, StringComparison.OrdinalIgnoreCase)) ?? Targets.FirstOrDefault();
        Problem = list.Problem ?? "";
        var enabled = list.Sources.Count(source => source.Enabled);
        Status = list.Sources.Count == 0 ? (list.Problem is null ? "No package sources are configured for this project." : "")
            : $"{list.Sources.Count} source{(list.Sources.Count == 1 ? "" : "s")}, {enabled} enabled{(list.Config.Mapping.IsEmpty ? "" : "; packageSourceMapping decides which source each package comes from")}.";
        _loadedFor = directory;
        OnPropertyChanged(nameof(NameProblem));
        AddCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ enable, disable, remove

    [RelayCommand]
    private Task ToggleAsync(PackageFeedSourceRow? row) => row is null ? Task.CompletedTask
        : ChangeAsync(row.Enabled ? $"Disabling {row.Name}…" : $"Enabling {row.Name}…",
            new(row.Enabled ? PackageFeedChangeKind.Disable : PackageFeedChangeKind.Enable, row.Name, row.Source.ConfigFile), null,
            $"{row.Name} is {(row.Enabled ? "disabled" : "enabled")}.");

    [RelayCommand]
    private async Task RemoveAsync(PackageFeedSourceRow? row)
    {
        if (row is null) return;
        if (!await _dialogs.ConfirmAsync("Remove package source",
                $"Remove {row.Name} ({row.Address}) from {row.Source.ConfigFile ?? "the NuGet configuration"}? Packages from it will no longer restore unless another source has them."))
        {
            Status = "Nothing was removed.";
            return;
        }
        await ChangeAsync($"Removing {row.Name}…", new(PackageFeedChangeKind.Remove, row.Name, row.Source.ConfigFile), null, $"{row.Name} was removed.");
    }

    // ------------------------------------------------------------------ add

    private bool CanAdd() => NewName.Trim().Length > 0 && PackageFeedList.NameProblem(NewName, Sources.Select(row => row.Name)) is null
        && AddressCheck.Problem is null && CredentialProblem is null && SelectedTarget is not null;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        var name = NewName.Trim();
        var address = NewAddress.Trim();
        var user = AcceptsCredentials ? NewUserName.Trim() : "";
        var target = SelectedTarget!;
        var added = false;
        await ChangeAsync($"Adding {name}…", new(PackageFeedChangeKind.Add, name, target.Path, address, user.Length == 0 ? null : user),
            user.Length == 0 ? null : _password, $"{name} was added to {target.Path}.", () => added = true);
        if (!added)
        {
            return;
        }
        NewName = "";
        NewAddress = "";
        NewUserName = "";
        ClearPassword();
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (_files is null)
        {
            return;
        }
        var folder = await _files.OpenFolderAsync("Choose the folder that holds the packages", Directory.Exists(NewAddress.Trim()) ? NewAddress.Trim() : _solutionDirectory());
        if (folder is not null)
        {
            NewAddress = folder;
        }
    }

    private void ClearPassword()
    {
        _password = null;
        HasPassword = false;
        _messenger.Send(new PackageFeedPasswordClearedMessage(this));
    }

    /// <summary>
    /// One change: save open documents (a nuget.config may be open), run the command, then read the sources here and in the dropdown again,
    /// and search again once the pane is free. The command's output goes to the package output with the password hidden.
    /// </summary>
    private async Task ChangeAsync(string busy, PackageFeedChange change, string? password, string done, Action? succeeded = null)
    {
        if (_directory() is not { } directory)
        {
            return;
        }
        var changed = false;
        await _run(busy, async token =>
        {
            Status = busy;
            Problem = "";
            PackageProcessResult result;
            try
            {
                if (!await _saveBeforeChange())
                {
                    Status = "Nothing was changed because modified documents could not be saved.";
                    return;
                }
                token.ThrowIfCancellationRequested();
                result = await _service.ChangeFeedSourceAsync(directory, change, password, _output(), token);
            }
            catch (OperationCanceledException)
            {
                Status = "The change was cancelled.";
                throw;
            }
            // The pane's status says it too; the messages here never hold the password (it is not part of any command's error).
            catch (Exception ex)
            {
                Status = "";
                Problem = ex.Message;
                throw;
            }
            changed = true;
            if (result.ExitCode == 0)
            {
                Status = done;
                Problem = "";
                succeeded?.Invoke();
            }
            else
            {
                Status = "";
                Problem = Describe(result);
            }
            var list = await _service.ListFeedSourcesAsync(directory, _solutionDirectory(), token);
            token.ThrowIfCancellationRequested();
            _loadGeneration++;
            var problem = Problem;
            var status = Status;
            Apply(list, directory);
            if (problem.Length > 0)
            {
                Problem = problem;
            }
            Status = status;
            await _sourcesChanged(token);
        });
        if (changed)
        {
            await _afterChange();
        }
    }

    /// <summary>The SDK's error lines, which name the problem ("The name specified has already been added…"), without the rest.</summary>
    private static string Describe(PackageProcessResult result)
    {
        var lines = result.Display.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).ToArray();
        var errors = lines.Where(line => line.StartsWith("error", StringComparison.OrdinalIgnoreCase)).Select(line => line["error".Length..].TrimStart(':', ' ')).Where(line => line.Length > 0).ToArray();
        var text = string.Join(" ", errors.Length > 0 ? errors : lines.TakeLast(3));
        return text.Length == 0 ? $"dotnet nuget exited with code {result.ExitCode}." : text.Length > 600 ? text[..600] + "…" : text;
    }
}
