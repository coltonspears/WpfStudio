using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.GitClone;

/// <summary>What cloning needs of the window.</summary>
public interface IGitCloneHost
{
    /// <summary>The solution opened last, beside whose repository a new one is likely to belong.</summary>
    string? LastWorkspace { get; }
    string? ClipboardText { get; }
    Task<string?> PickFolderAsync(string title, string? start);
    Task OpenClonedAsync(string path);
    void ShowFolder(string path);
    void SaveCloneFolder();
}

/// <summary>A solution or project of the cloned repository.</summary>
public sealed record ClonedWorkspace(string Path, string Name, string Folder);

/// <summary>Clone a repository: its address, where to put it, then the solution to open.</summary>
public sealed partial class GitCloneViewModel(IGitCloneHost host, Func<GitCloneRequest, Action<string>, CancellationToken, Task> clone, SynchronizationContext? ui = null) : ObservableObject
{
    private CancellationTokenSource? _cancel;
    private bool _nameIsTyped;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(Target))]
    [NotifyCanExecuteChangedFor(nameof(CloneCommand))]
    public partial string Address { get; set; } = "";

    /// <summary>The folder that will hold the repository's own. Kept for the next clone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(Target))]
    [NotifyCanExecuteChangedFor(nameof(CloneCommand))]
    public partial string ParentFolder { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(Target))]
    [NotifyCanExecuteChangedFor(nameof(CloneCommand))]
    public partial string FolderName { get; set; } = "";

    [ObservableProperty]
    public partial string Branch { get; set; } = "";

    [ObservableProperty]
    public partial bool LatestOnly { get; set; }

    [ObservableProperty]
    public partial bool Submodules { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormShown), nameof(Problem))]
    [NotifyCanExecuteChangedFor(nameof(CloneCommand), nameof(CloseCommand), nameof(StopCommand))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial string Stage { get; private set; } = "";

    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    /// <summary>What there is to open in the new repository, once it is cloned and there is a choice.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormShown), nameof(IsDone), nameof(DoneText))]
    public partial IReadOnlyList<ClonedWorkspace>? Found { get; private set; }

    public bool IsDone => Found is not null;
    public bool IsFormShown => !IsRunning && !IsDone;
    public string DoneText => Found is { Count: > 0 } ? "Choose what to open" : "It holds no solution or project to open.";
    public string Target => ParentFolder.Trim().Length > 0 && FolderName.Trim().Length > 0 ? Path.Combine(ParentFolder.Trim(), FolderName.Trim()) : "";

    /// <summary>Why the clone cannot start; nothing before an address is entered.</summary>
    public string Problem => Address.Trim().Length == 0 ? "" : FindProblem() ?? "";

    public async Task OpenAsync()
    {
        if (IsRunning)
        {
            IsOpen = true;
            return;
        }
        Found = null;
        Error = "";
        Address = GitCloneAddress.IsLikely(host.ClipboardText) ? GitCloneAddress.Normalize(host.ClipboardText!) : "";
        Branch = "";
        _nameIsTyped = false;
        FolderName = GitCloneAddress.FolderName(Address);
        IsOpen = true;
        if (ParentFolder.Length > 0) return;
        var last = host.LastWorkspace;
        var suggested = await Task.Run(() => SuggestedParent(last));
        if (ParentFolder.Length == 0) ParentFolder = suggested;
    }

    partial void OnAddressChanged(string value)
    {
        if (!_nameIsTyped) SetFolderName(GitCloneAddress.FolderName(value));
    }

    partial void OnFolderNameChanged(string value) => _nameIsTyped = value.Length > 0 && value != GitCloneAddress.FolderName(Address);

    private void SetFolderName(string name)
    {
        FolderName = name;
        _nameIsTyped = false;
    }

    private string? FindProblem()
    {
        if (GitCloneAddress.Problem(Address) is { } address) return address;
        if (!Path.IsPathFullyQualified(ParentFolder.Trim())) return "Choose the folder to clone into";
        var name = FolderName.Trim();
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "Enter a name for the new folder";
        if (File.Exists(Target) || Directory.Exists(Target) && Directory.EnumerateFileSystemEntries(Target).Any()) return $"{Target} already exists";
        return null;
    }

    private bool CanClone => !IsRunning && Address.Trim().Length > 0 && FindProblem() is null;

    [RelayCommand(CanExecute = nameof(CanClone))]
    private async Task CloneAsync()
    {
        var request = new GitCloneRequest(Address, Target, Branch.Trim() is { Length: > 0 } branch ? branch : null, LatestOnly, Submodules);
        using var cancel = _cancel = new CancellationTokenSource();
        Error = "";
        Percent = 0;
        Stage = "Connecting…";
        IsRunning = true;
        try
        {
            await clone(request, Report, cancel.Token);
            host.SaveCloneFolder();
            var found = await Task.Run(() => FindWorkspaces(request.Target), cancel.Token);
            if (found.Count == 1) await OpenFoundAsync(found[0]);
            else Found = found;
        }
        catch (OperationCanceledException)
        {
            Error = "Cancelled. Nothing was kept.";
        }
        catch (Win32Exception)
        {
            Error = "Git was not found. Install Git for Windows, then restart WpfStudio.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Error = exception.Message;
        }
        finally
        {
            _cancel = null;
            IsRunning = false;
        }
    }

    private void Report(string line)
    {
        if (GitCloneProgress.Parse(line) is not { } progress) return;
        if (ui is null) Show();
        else ui.Post(_ => Show(), null);

        void Show()
        {
            // A submodule starts over; the bar does not go back for it.
            Percent = Math.Max(Percent, progress.Percent);
            Stage = progress.Text;
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop()
    {
        Stage = "Cancelling…";
        _cancel?.Cancel();
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (await host.PickFolderAsync("Choose the folder to clone into", ParentFolder) is { Length: > 0 } folder) ParentFolder = folder;
    }

    [RelayCommand]
    private async Task OpenFoundAsync(ClonedWorkspace? workspace)
    {
        if (workspace is null) return;
        IsOpen = false;
        await host.OpenClonedAsync(workspace.Path);
    }

    [RelayCommand]
    private void ShowFolder() => host.ShowFolder(Target);

    private bool CanClose => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanClose))]
    private void Close() => IsOpen = false;

    /// <summary>Beside the repository worked in last, or where Visual Studio puts repositories.</summary>
    internal static string SuggestedParent(string? lastWorkspace)
    {
        for (var folder = Path.GetDirectoryName(lastWorkspace); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            // In a worktree .git is a file, and the folder beside it is no place for other repositories.
            if (Directory.Exists(Path.Combine(folder, ".git")) && Path.GetDirectoryName(folder) is { } parent) return parent;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "repos");
    }

    /// <summary>The solutions of a repository, those nearest to its root first, or its projects when it has none.</summary>
    internal static IReadOnlyList<ClonedWorkspace> FindWorkspaces(string root)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
        var files = Directory.EnumerateFiles(root, "*", options).Where(file => Path.GetExtension(file).ToLowerInvariant() is ".sln" or ".slnx" or ".csproj").ToArray();
        var solutions = files.Where(file => !file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToArray();
        return [.. (solutions.Length > 0 ? solutions : files)
            .Select(file => new ClonedWorkspace(file, Path.GetFileName(file), Path.GetRelativePath(root, Path.GetDirectoryName(file)!) is var folder && folder == "." ? "" : folder))
            .OrderBy(file => file.Folder.Length == 0 ? 0 : file.Folder.Split(Path.DirectorySeparatorChar).Length)
            .ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .Take(200)];
    }
}
