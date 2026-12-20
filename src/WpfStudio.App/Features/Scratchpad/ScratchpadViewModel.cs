using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Scratchpad;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Features.Scratchpad;

/// <summary>What the scratchpad commands need from the shell. The shell implements it in ShellViewModel.Scratchpad.cs.</summary>
public interface IScratchpadHost
{
    string DataDirectory { get; }
    IUiDispatcher Dispatcher { get; }
    /// <summary>The active editor, or the one that was active before a tool pane took the focus.</summary>
    EditorViewModel? CurrentEditor { get; }
    /// <summary>The project Build project builds, or null.</summary>
    WorkspaceProject? CurrentProject { get; }
    Task OpenDocumentAsync(string path);
    Task<bool> SaveDocumentAsync(EditorViewModel editor);
    /// <summary>Closes the tab of <paramref name="path"/> without asking, discarding unsaved text.</summary>
    Task CloseDocumentAsync(string path);
    /// <summary>Moves an open tab to the file's new path, keeping unsaved text.</summary>
    Task FollowRenameAsync(string from, string to);
    Task NavigateAsync(string path, int line, int column);
    Task<bool> ConfirmAsync(string title, string message);
    void AppendOutput(string text);
    void ShowOutput();
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed; the designer's native preview must not cover it.</summary>
    void OverlayChanged();
}

/// <summary>A scratchpad in the open list: its name, when it last changed and its first line of code.</summary>
public sealed record ScratchpadListEntry(ScratchpadFile File)
{
    public string Name => File.DisplayName;

    public string Changed => File.LastChanged.Date == DateTime.Today
        ? File.LastChanged.ToString("t", CultureInfo.CurrentCulture)
        : File.LastChanged.ToString("d MMM yyyy", CultureInfo.CurrentCulture);

    public string FirstLine => File.FirstCodeLine.Length == 0 ? "No code yet" : File.FirstCodeLine;
}

/// <summary>A choice of the version dropdown: <see cref="Version"/> is what goes after the @.</summary>
public sealed record ScratchpadVersionChoice(string Label, string Version)
{
    public override string ToString() => Label;
}

/// <summary>Which of the scratchpad overlay's two forms shows.</summary>
public enum ScratchpadOverlayForm { None, List, AddPackage }

/// <summary>
/// C# scratchpads: single files in the data folder run with <c>dotnet run file.cs</c>. New and Open make one a normal editor
/// tab; Run saves and runs the active one with its output in the Output pane; Reference the current project and Add package
/// edit the file's directives. The work itself is in WpfStudio.Core.Scratchpad; this keeps the commands, the open list and
/// the Add package form.
/// </summary>
public sealed partial class ScratchpadViewModel : ObservableObject, IDisposable
{
    private readonly IScratchpadHost _host;
    private readonly List<ScratchpadListEntry> _all = [];
    private CancellationTokenSource? _run;
    private CancellationTokenSource? _lookup;
    private bool _choosingSuggestion;
    private bool _disposed;

    public ScratchpadViewModel(IScratchpadHost host)
    {
        _host = host;
        Store = ScratchpadStore.InDataDirectory(host.DataDirectory);
    }

    public ScratchpadStore Store { get; }
    /// <summary>Runs the files; tests put a stand-in here. It remembers the SDK check for the session.</summary>
    public IScratchpadRunner Runner { get; set; } = new ScratchpadRunner();
    /// <summary>Every version of a package id (<c>dotnet package search --exact-match</c>); tests put a stand-in here.</summary>
    public Func<string, string, CancellationToken, Task<ScratchpadPackageSearch>> FindVersions { get; set; } = ScratchpadPackages.FindVersionsAsync;
    /// <summary>Package ids for what has been typed; tests put a stand-in here.</summary>
    public Func<string, string, CancellationToken, Task<ScratchpadPackageSearch>> Suggest { get; set; } = (text, directory, token) => ScratchpadPackages.SuggestAsync(text, directory, 8, token);
    /// <summary>How long typing must pause before the package source is asked; tests shorten it.</summary>
    public TimeSpan LookupDelay { get; set; } = TimeSpan.FromMilliseconds(450);

    // ------------------------------------------------------------------ Overlay

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverlayOpen), nameof(IsListOpen), nameof(IsAddPackageOpen))]
    public partial ScratchpadOverlayForm Overlay { get; private set; }

    public bool IsOverlayOpen => Overlay != ScratchpadOverlayForm.None;
    public bool IsListOpen => Overlay == ScratchpadOverlayForm.List;
    public bool IsAddPackageOpen => Overlay == ScratchpadOverlayForm.AddPackage;

    partial void OnOverlayChanged(ScratchpadOverlayForm value)
    {
        if (value != ScratchpadOverlayForm.AddPackage) CancelLookup();
        _host.OverlayChanged();
    }

    [RelayCommand]
    private void Close()
    {
        Overlay = ScratchpadOverlayForm.None;
        IsRenaming = false;
    }

    // ------------------------------------------------------------------ The active scratchpad

    /// <summary>The current editor when it shows a scratchpad.</summary>
    public EditorViewModel? Editor => _host.CurrentEditor is { } editor && Store.Contains(editor.State.Path) ? editor : null;
    public bool IsScratchpadActive => Editor is not null;

    /// <summary>The shell calls this when the active document changes.</summary>
    public void ActiveDocumentChanged()
    {
        OnPropertyChanged(nameof(IsScratchpadActive));
        RunCommand.NotifyCanExecuteChanged();
        ReferenceProjectCommand.NotifyCanExecuteChanged();
        AddPackageCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ New and the open list

    [RelayCommand]
    private async Task NewAsync()
    {
        var path = await Task.Run(() => Store.Create());
        // From the open list, the new tab must not stay under the overlay.
        Close();
        await _host.OpenDocumentAsync(path);
        _host.ShowStatus($"New scratchpad {Path.GetFileNameWithoutExtension(path)}. Run it with Ctrl+Alt+F5.");
    }

    public ObservableCollection<ScratchpadListEntry> Items { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedCommand), nameof(DeleteCommand), nameof(RenameCommand))]
    public partial ScratchpadListEntry? Selected { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial string ListStatus { get; private set; } = "";

    partial void OnQueryChanged(string value) => ApplyQuery();

    [RelayCommand]
    private async Task OpenListAsync()
    {
        Query = "";
        IsRenaming = false;
        await ReloadAsync(null);
        Overlay = ScratchpadOverlayForm.List;
    }

    private async Task ReloadAsync(string? select)
    {
        var files = await Task.Run(Store.List);
        _all.Clear();
        _all.AddRange(files.Select(file => new ScratchpadListEntry(file)));
        ApplyQuery(select);
    }

    private void ApplyQuery(string? select = null)
    {
        var words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = _all.Where(entry => words.All(word => entry.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || entry.FirstLine.Contains(word, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        Items.Clear();
        foreach (var entry in shown) Items.Add(entry);
        Selected = (select is null ? null : Items.FirstOrDefault(entry => entry.File.Path.Equals(select, StringComparison.OrdinalIgnoreCase))) ?? Items.FirstOrDefault();
        ListStatus = _all.Count == 0 ? "No scratchpads yet. New scratchpad makes one."
            : Items.Count == 0 ? "No scratchpad matches."
            : _all.Count == 1 ? "1 scratchpad" : _all.Count.ToString(CultureInfo.CurrentCulture) + " scratchpads";
    }

    /// <summary>Up and Down in the filter box move through the list, as in the command palette.</summary>
    [RelayCommand]
    private void MoveSelection(string? delta)
    {
        if (Items.Count == 0 || !int.TryParse(delta, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var step)) return;
        var index = Selected is null ? -1 : Items.IndexOf(Selected);
        Selected = Items[Math.Clamp(index + step, 0, Items.Count - 1)];
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task OpenSelectedAsync()
    {
        if (Selected is not { } entry) return;
        Close();
        await _host.OpenDocumentAsync(entry.File.Path);
    }

    private bool HasSelection() => Selected is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync()
    {
        if (Selected is not { } entry) return;
        if (!await _host.ConfirmAsync("Delete scratchpad", $"Delete {entry.Name}? The file is removed from the scratchpads folder and cannot be restored from here.")) return;
        if (IsRunningFile(entry.File.Path)) StopRun();
        await _host.CloseDocumentAsync(entry.File.Path);
        try
        {
            Store.Delete(entry.File.Path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ListStatus = "Could not delete " + entry.Name + ": " + exception.Message;
            return;
        }
        _host.ShowStatus("Deleted " + entry.Name);
        await ReloadAsync(null);
    }

    // ------------------------------------------------------------------ Rename (inline in the list)

    [ObservableProperty]
    public partial bool IsRenaming { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitRenameCommand))]
    public partial string RenameText { get; set; } = "";

    public string RenameError => IsRenaming && RenameText.Trim().Length > 0 ? ScratchpadStore.NameError(RenameText) ?? _renameFailure : "";
    private string _renameFailure = "";

    partial void OnRenameTextChanged(string value)
    {
        _renameFailure = "";
        OnPropertyChanged(nameof(RenameError));
    }

    partial void OnIsRenamingChanged(bool value) => OnPropertyChanged(nameof(RenameError));

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Rename()
    {
        if (Selected is not { } entry) return;
        RenameText = entry.Name;
        IsRenaming = true;
    }

    [RelayCommand]
    private void CancelRename() => IsRenaming = false;

    [RelayCommand(CanExecute = nameof(CanCommitRename))]
    private async Task CommitRenameAsync()
    {
        if (Selected is not { } entry || !IsRenaming) return;
        if (IsRunningFile(entry.File.Path))
        {
            _renameFailure = "Stop the scratchpad's run first.";
            OnPropertyChanged(nameof(RenameError));
            return;
        }
        string renamed;
        try
        {
            renamed = Store.Rename(entry.File.Path, RenameText);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _renameFailure = exception.Message;
            OnPropertyChanged(nameof(RenameError));
            return;
        }
        IsRenaming = false;
        if (!string.Equals(renamed, entry.File.Path, StringComparison.Ordinal)) await _host.FollowRenameAsync(entry.File.Path, renamed);
        _host.ShowStatus($"Renamed {entry.Name} to {Path.GetFileNameWithoutExtension(renamed)}");
        await ReloadAsync(renamed);
    }

    private bool CanCommitRename() => ScratchpadStore.NameError(RenameText) is null;

    // ------------------------------------------------------------------ Run and stop

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StopCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>"Building Scratch 1…", "Running Scratch 1…", then how the last run ended.</summary>
    [ObservableProperty]
    public partial string RunStatus { get; private set; } = "";

    /// <summary>The last run's compiler messages and the frames of its exception, for tests and for a later richer view.</summary>
    public ScratchpadRunResult? LastResult { get; private set; }
    private string? _runningPath;

    private bool IsRunningFile(string path) => IsRunning && string.Equals(_runningPath, path, StringComparison.OrdinalIgnoreCase);
    private bool CanRun() => !IsRunning && Editor is not null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (Editor is not { } editor)
        {
            _host.ShowStatus("Run scratchpad runs the scratchpad in the active tab. New scratchpad or Open scratchpad… gives you one.");
            return;
        }
        var path = editor.State.Path;
        var name = Path.GetFileNameWithoutExtension(path);
        if ((editor.State.IsDirty || !File.Exists(path)) && !await _host.SaveDocumentAsync(editor))
        {
            _host.ShowStatus($"{name} was not saved, so it was not run");
            return;
        }
        using var run = new CancellationTokenSource();
        _run = run;
        _runningPath = path;
        IsRunning = true;
        var output = new OutputBatch(this, name);
        try
        {
            var check = await Runner.CheckSdkAsync(Store.Folder, run.Token);
            if (!check.CanRun)
            {
                Report(check.Message);
                return;
            }
            _host.AppendOutput("Scratchpad: " + name);
            _host.ShowOutput();
            Report($"Building {name}…");
            LastResult = await Runner.RunAsync(path, output, run.Token);
            output.Flush();
            await ReportResultAsync(name, path, LastResult);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            Report($"Could not start dotnet to run {name}: {exception.Message}. Install the .NET 10 SDK or later from https://dot.net.");
        }
        catch (OperationCanceledException)
        {
            Report($"Stopped {name}");
        }
        finally
        {
            output.Flush();
            if (ReferenceEquals(_run, run))
            {
                _run = null;
                _runningPath = null;
                IsRunning = false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => StopRun();

    private void StopRun()
    {
        try
        {
            _run?.Cancel();
        }
        catch (ObjectDisposedException) { }
    }

    private void Report(string status)
    {
        RunStatus = status;
        _host.ShowStatus(status);
    }

    private async Task ReportResultAsync(string name, string path, ScratchpadRunResult result)
    {
        var times = result.BuildTime is { } build && result.RunTime is { } running
            ? $"build {ScratchpadOutput.Seconds(build)} · run {ScratchpadOutput.Seconds(running)}"
            : ScratchpadOutput.Seconds(result.Elapsed);
        if (result.Cancelled)
        {
            _host.AppendOutput($"Scratchpad: {name} stopped after {ScratchpadOutput.Seconds(result.Elapsed)}");
            Report($"Stopped {name}");
            return;
        }
        var summary = ScratchpadOutput.Summary(result.Diagnostics, path);
        if (result.BuildFailed)
        {
            _host.AppendOutput($"Scratchpad: {name} did not build · {(summary.Length > 0 ? summary : "see the messages above")} · {ScratchpadOutput.Seconds(result.Elapsed)}");
            Report(summary.Length > 0 ? summary : $"{name} did not build; the Output pane says why");
            // The Output pane is plain text, so the first error is shown where it is instead.
            if (result.Diagnostics.FirstOrDefault(diagnostic => diagnostic.IsError && diagnostic.HasLocation && ScratchpadOutput.SamePath(diagnostic.Path, path)) is { } first)
                await _host.NavigateAsync(path, first.Line, first.Column);
            return;
        }
        var exit = "exit code " + (result.ExitCode ?? 0).ToString(CultureInfo.InvariantCulture);
        _host.AppendOutput($"Scratchpad: {name} ended · {exit} · {times}" + (summary.Length > 0 ? " · " + summary : ""));
        if (result.ExitCode is not 0 && result.Frames.Count > 0)
        {
            var frame = result.Frames[0];
            Report($"{name} stopped with an exception at line {frame.Line.ToString(CultureInfo.InvariantCulture)} · {exit}");
            await _host.NavigateAsync(path, frame.Line, 1);
            return;
        }
        Report($"{name} ran · {exit} · {times}" + (summary.Length > 0 ? " · " + summary : ""));
    }

    /// <summary>
    /// Collects a run's lines from the runner's thread and hands them to the Output pane in batches, at most ten a second, so
    /// a program that prints without pause cannot flood the window. Lines beyond what the pane keeps are counted, not shown.
    /// </summary>
    private sealed class OutputBatch(ScratchpadViewModel owner, string name) : IScratchpadRunListener
    {
        private const int MaxQueued = 5000;
        private readonly ConcurrentQueue<string> _lines = new();
        private int _scheduled;
        private int _dropped;

        public void PhaseChanged(ScratchpadPhase phase, TimeSpan? buildTime)
        {
            if (phase != ScratchpadPhase.Running) return;
            var built = buildTime is { } time ? $" (built in {ScratchpadOutput.Seconds(time)})" : "";
            owner._host.Dispatcher.Post(() =>
            {
                if (owner.IsRunning) owner.Report($"Running {name}…{built}");
            });
        }

        public void Line(string text, bool isError)
        {
            if (_lines.Count >= MaxQueued)
            {
                Interlocked.Increment(ref _dropped);
                return;
            }
            _lines.Enqueue(text);
            if (Interlocked.Exchange(ref _scheduled, 1) == 0)
                Task.Delay(100).ContinueWith(_ => owner._host.Dispatcher.Post(Flush), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Forget();
        }

        /// <summary>Writes what has arrived. Safe to call again; it only writes lines not yet written.</summary>
        public void Flush()
        {
            Interlocked.Exchange(ref _scheduled, 0);
            var lines = new List<string>();
            while (_lines.TryDequeue(out var line)) lines.Add(line);
            var dropped = Interlocked.Exchange(ref _dropped, 0);
            if (dropped > 0) lines.Add($"… {dropped.ToString(CultureInfo.CurrentCulture)} more lines were left out here; the program printed faster than the Output pane can show.");
            if (lines.Count > 0 && !owner._disposed) owner._host.AppendOutput(string.Join(Environment.NewLine, lines));
        }
    }

    // ------------------------------------------------------------------ Reference the current project

    [RelayCommand(CanExecute = nameof(IsScratchpadActive))]
    private async Task ReferenceProjectAsync()
    {
        if (Editor is not { } editor) return;
        if (_host.CurrentProject is not { } project)
        {
            _host.ShowStatus("Open a solution and select a project in Solution Explorer (or set a startup project) to reference it from the scratchpad");
            return;
        }
        var projectText = string.IsNullOrWhiteSpace(project.TargetFramework) && File.Exists(project.ProjectPath) ? await File.ReadAllTextAsync(project.ProjectPath) : null;
        var frameworks = ScratchpadProjects.Frameworks(project.TargetFramework, projectText);
        ScratchpadProjectChange change;
        try
        {
            change = ScratchpadProjects.Toggle(editor.State.Content, editor.State.Path, project.ProjectPath, project.Name, frameworks, project.IsSdkStyle);
        }
        catch (InvalidOperationException exception)
        {
            _host.ShowStatus(exception.Message);
            return;
        }
        Apply(editor, change.Text);
        _host.ShowStatus(change.Status);
    }

    /// <summary>Puts <paramref name="text"/> into the editor as one undoable change of only the part that differs.</summary>
    private static void Apply(EditorViewModel editor, string text)
    {
        var before = editor.State.Content;
        if (string.Equals(before, text, StringComparison.Ordinal)) return;
        var start = 0;
        while (start < before.Length && start < text.Length && before[start] == text[start]) start++;
        var end = 0;
        while (end < before.Length - start && end < text.Length - start && before[^(end + 1)] == text[^(end + 1)]) end++;
        var replacement = new TextReplacement(start, before.Length - start - end, text[start..(text.Length - end)]);
        if (editor.ApplyReplacements?.Invoke([replacement]) != true) editor.State.Content = text;
    }

    // ------------------------------------------------------------------ Add package

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PackageIdError))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmAddPackageCommand))]
    public partial string PackageId { get; set; } = "";

    public string PackageIdError => ScratchpadPackages.IdError(PackageId) ?? "";
    public ObservableCollection<string> Suggestions { get; } = [];

    [ObservableProperty]
    public partial string? SelectedSuggestion { get; set; }

    public ObservableCollection<ScratchpadVersionChoice> Versions { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmAddPackageCommand))]
    public partial ScratchpadVersionChoice? SelectedVersion { get; set; }

    /// <summary>"Looking up versions…", what the source said when it could not answer, or "".</summary>
    [ObservableProperty]
    public partial string LookupStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsLookingUp { get; private set; }

    [RelayCommand(CanExecute = nameof(IsScratchpadActive))]
    private void AddPackage()
    {
        if (Editor is null) return;
        _choosingSuggestion = true;
        PackageId = "";
        SelectedSuggestion = null;
        _choosingSuggestion = false;
        Suggestions.Clear();
        Versions.Clear();
        SelectedVersion = null;
        LookupStatus = "Type a package id, such as Humanizer.Core.";
        Overlay = ScratchpadOverlayForm.AddPackage;
    }

    partial void OnPackageIdChanged(string value)
    {
        Versions.Clear();
        SelectedVersion = null;
        if (_choosingSuggestion) return;
        StartLookup(value.Trim(), suggest: true);
    }

    partial void OnSelectedSuggestionChanged(string? value)
    {
        if (value is null || _choosingSuggestion) return;
        _choosingSuggestion = true;
        try
        {
            PackageId = value;
            SelectedSuggestion = null;
        }
        finally
        {
            _choosingSuggestion = false;
        }
        Suggestions.Clear();
        StartLookup(value, suggest: false);
    }

    private void StartLookup(string text, bool suggest)
    {
        CancelLookup();
        if (!suggest) Suggestions.Clear();
        if (text.Length == 0)
        {
            Suggestions.Clear();
            LookupStatus = "Type a package id, such as Humanizer.Core.";
            IsLookingUp = false;
            return;
        }
        var lookup = _lookup = new CancellationTokenSource();
        LookupAsync(text, suggest, lookup.Token).Forget(fault => _host.Dispatcher.Post(() =>
        {
            if (ReferenceEquals(_lookup, lookup))
            {
                LookupStatus = fault.Message;
                IsLookingUp = false;
            }
        }));
    }

    private void CancelLookup()
    {
        var lookup = _lookup;
        _lookup = null;
        // Not disposed: the lookup it cancels may still be registering on its token.
        lookup?.Cancel();
    }

    private async Task LookupAsync(string text, bool suggest, CancellationToken token)
    {
        try
        {
            await Task.Delay(LookupDelay, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        var valid = ScratchpadPackages.IsValidId(text);
        IsLookingUp = true;
        LookupStatus = valid ? "Looking up versions of " + text + "…" : "";
        var folder = Directory.Exists(Store.Folder) ? Store.Folder : Path.GetTempPath();
        try
        {
            // Both answers come from processes; ask at once and show each when it arrives.
            var suggestions = suggest && text.Length >= 2 ? Suggest(text, folder, token) : null;
            var versions = valid ? FindVersions(text, folder, token) : null;
            if (versions is not null) ShowVersions(text, await versions);
            if (suggestions is not null) ShowSuggestions(text, await suggestions);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (token.IsCancellationRequested) return;
        IsLookingUp = false;
        if (!valid) LookupStatus = "";
    }

    private void ShowSuggestions(string text, ScratchpadPackageSearch search)
    {
        if (!string.Equals(text, PackageId.Trim(), StringComparison.Ordinal)) return;
        Suggestions.Clear();
        foreach (var id in ScratchpadPackages.Ids(search).Where(id => !id.Equals(text, StringComparison.OrdinalIgnoreCase)).Take(8)) Suggestions.Add(id);
    }

    private void ShowVersions(string id, ScratchpadPackageSearch search)
    {
        if (!string.Equals(id, PackageId.Trim(), StringComparison.Ordinal)) return;
        Versions.Clear();
        var all = ScratchpadPackages.Versions(search, id, includePrerelease: true);
        var stable = all.FirstOrDefault(version => !WpfStudio.Core.Packages.PackageVersions.IsPrerelease(version));
        if (stable is not null) Versions.Add(new($"Latest stable ({stable})", stable));
        foreach (var version in all) Versions.Add(new(WpfStudio.Core.Packages.PackageVersions.IsPrerelease(version) ? version + " (prerelease)" : version, version));
        if (all.Count == 0)
        {
            // Without an answer the restore can still pick the newest stable version when the scratchpad runs.
            Versions.Add(new("Latest stable when it runs (@*)", "*"));
            LookupStatus = search.Problem.Length > 0
                ? "Could not read the versions: " + search.Problem
                : $"No package called {id} was found in the package sources.";
        }
        else LookupStatus = all.Count == 1 ? "1 version" : all.Count.ToString(CultureInfo.CurrentCulture) + " versions";
        SelectedVersion = Versions.FirstOrDefault();
    }

    private bool CanConfirmAddPackage() => ScratchpadPackages.IsValidId(PackageId) && SelectedVersion is not null;

    [RelayCommand(CanExecute = nameof(CanConfirmAddPackage))]
    private void ConfirmAddPackage()
    {
        if (Editor is not { } editor || SelectedVersion is not { } version || !ScratchpadPackages.IsValidId(PackageId)) return;
        var id = PackageId.Trim();
        Apply(editor, ScratchpadDirectives.SetPackage(editor.State.Content, id, version.Version));
        Close();
        _host.ShowStatus($"Added #:package {id}@{version.Version}. The next run restores it.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopRun();
        CancelLookup();
    }
}
