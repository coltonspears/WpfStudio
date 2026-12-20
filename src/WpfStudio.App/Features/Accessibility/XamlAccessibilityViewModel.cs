using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Accessibility;
using WpfStudio.Core.IO;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Accessibility;

/// <summary>What the accessibility checker needs from the shell.</summary>
public interface IXamlAccessibilityHost
{
    WorkspaceSnapshot? Workspace { get; }
    IReadOnlyList<EditorViewModel> Documents { get; }
    /// <summary>The folder the language worker reads the checker's settings from.</summary>
    string DataDirectory { get; }
    Task OpenDocumentAsync(string path);
    /// <summary>The settings file changed: open XAML editors and the project pass must check again.</summary>
    void AccessibilitySettingsChanged();
    /// <summary>The overlay opened or closed, which the designer's native preview must make room for.</summary>
    void AccessibilityOverlayChanged();
    void ShowStatus(string status);
}

/// <summary>One rule in the settings: its id and title, and a choice of how loudly it reports.</summary>
public sealed partial class AccessibilityRuleSetting : ObservableObject
{
    public AccessibilityRuleSetting(AccessibilityRule rule, AccessibilityLevel level)
    {
        Rule = rule;
        Choices = [new(AccessibilityLevel.Default, "Default: " + rule.DefaultText), new(AccessibilityLevel.Off, "Off"),
            new(AccessibilityLevel.Suggestion, "Suggestion"), new(AccessibilityLevel.Warning, "Warning")];
        Selected = Choices.First(choice => choice.Level == level);
    }

    public AccessibilityRule Rule { get; }
    public string Id => Rule.Id;
    public string Title => Rule.Title;
    public string Description => Rule.Description;
    public IReadOnlyList<AccessibilityLevelChoice> Choices { get; }

    [ObservableProperty]
    public partial AccessibilityLevelChoice Selected { get; set; }

    /// <summary>What the screen reader says for the combo box: the rule, not just "Suggestion".</summary>
    public string AutomationName => $"{Id} {Title}";
}

public sealed record AccessibilityLevelChoice(AccessibilityLevel Level, string Text);

/// <summary>
/// The XAML accessibility checker as the user meets it outside the editor: its settings (on or off, and a level per rule) and
/// the report, which checks every XAML file of the loaded projects with the worker's project pass, then opens the result as a
/// read-only document. The overlay shows either the settings or the report's progress and result.
/// </summary>
public sealed partial class XamlAccessibilityViewModel : ObservableObject
{
    private readonly IXamlAccessibilityHost _host;
    private readonly WorkspaceClient _workspace;
    private readonly IClipboardService _clipboard;
    private long _generation;

    public XamlAccessibilityViewModel(IXamlAccessibilityHost host, WorkspaceClient workspace, IClipboardService clipboard)
    {
        _host = host;
        _workspace = workspace;
        _clipboard = clipboard;
        Rules = [.. AccessibilityRules.All.Select(rule => new AccessibilityRuleSetting(rule, AccessibilityLevel.Default))];
    }

    public string SettingsPath => XamlAccessibilitySettings.PathIn(_host.DataDirectory);

    // ------------------------------------------------------------------ The overlay

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => _host.AccessibilityOverlayChanged();

    /// <summary>True for the settings page, false for the report's progress and result.</summary>
    [ObservableProperty]
    public partial bool IsSettingsPage { get; set; } = true;

    [RelayCommand]
    private void Close()
    {
        // Closing while the report runs stops it; what was checked so far is still shown.
        if (IsReportRunning) RunReportCancelCommand.Execute(null);
        IsOpen = false;
    }

    // ------------------------------------------------------------------ Settings

    [ObservableProperty]
    public partial bool Enabled { get; set; } = true;

    public IReadOnlyList<AccessibilityRuleSetting> Rules { get; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    [RelayCommand]
    private void OpenSettings()
    {
        if (IsReportRunning)
        {
            IsSettingsPage = false;
            IsOpen = true;
            return;
        }
        var settings = XamlAccessibilitySettings.Load(SettingsPath, out var problem);
        Enabled = settings.Enabled;
        foreach (var rule in Rules) rule.Selected = rule.Choices.First(choice => choice.Level == settings.LevelOf(rule.Id));
        // The defaults stand in for a file that could not be read; Save keeps that file beside the new one.
        Error = problem is null ? null
            : $"{XamlAccessibilitySettings.FileName} could not be read ({problem}), so the defaults are shown. Save keeps a copy of that file beside it before replacing it.";
        IsSettingsPage = true;
        IsOpen = true;
    }

    [RelayCommand]
    private void ResetRules()
    {
        foreach (var rule in Rules) rule.Selected = rule.Choices[0];
        Enabled = true;
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        var settings = new XamlAccessibilitySettings { Enabled = Enabled };
        foreach (var rule in Rules.Where(rule => rule.Selected.Level != AccessibilityLevel.Default)) settings.Levels[rule.Id] = rule.Selected.Level;
        string? kept;
        try
        {
            kept = await settings.SaveAsync(SettingsPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Error = "The settings could not be saved: " + exception.Message;
            return;
        }
        IsOpen = false;
        _host.AccessibilitySettingsChanged();
        _host.ShowStatus(kept is not null ? $"XAML accessibility checks updated; the unreadable settings were kept as {Path.GetFileName(kept)}"
            : Enabled ? "XAML accessibility checks updated" : "XAML accessibility checks are off");
    }

    // ------------------------------------------------------------------ The report

    [ObservableProperty]
    public partial bool IsReportRunning { get; set; }

    [ObservableProperty]
    public partial double ReportProgress { get; set; }

    [ObservableProperty]
    public partial string ReportStatus { get; set; } = "";

    /// <summary>The Markdown of the newest report, which "Copy as Markdown" copies.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyReportCommand))]
    public partial string? ReportMarkdown { get; set; }

    [ObservableProperty]
    public partial string? ReportPath { get; set; }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RunReportAsync(CancellationToken token)
    {
        if (_host.Workspace is not { } workspace)
        {
            _host.ShowStatus("Open a solution or project to check its XAML.");
            return;
        }
        var targets = workspace.Projects
            .Select(project => new AccessibilityReportTarget(project.Name, project.ProjectPath,
                project.Files.Count(file => !file.IsGenerated && file.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))))
            .ToArray();
        if (targets.All(target => target.XamlFiles == 0))
        {
            _host.ShowStatus("The loaded projects have no XAML files to check.");
            return;
        }
        // Open editors are checked as they are now, saved or not.
        var overlays = _host.Documents.Where(editor => editor.State.Extension == ".xaml")
            .Select(editor => new XamlDocumentOverlay(editor.State.Path, editor.State.Content, editor.State.Version)).ToArray();
        long generation = Interlocked.Increment(ref _generation);
        IsSettingsPage = false;
        IsOpen = true;
        IsReportRunning = true;
        ReportProgress = 0;
        ReportStatus = "Checking XAML…";
        ReportMarkdown = null;
        ReportPath = null;
        try
        {
            var progress = new Progress<AccessibilityReportProgress>(step =>
            {
                if (generation != _generation) return;
                ReportProgress = step.Total == 0 ? 1 : (double)step.Done / step.Total;
                ReportStatus = step.Done < step.Total ? $"Checking {step.Project} ({step.Done + 1} of {step.Total})…" : "Writing the report…";
            });
            var root = Path.GetDirectoryName(workspace.Path);
            // The worker does the checking; the run and the writing stay off the UI thread.
            var result = await Task.Run(() => AccessibilityReportRunner.RunAsync(targets,
                (project, cancel) => _workspace.AnalyzeXamlProjectAsync(new(generation, overlays, ProjectPath: project, MaximumDiagnostics: 2000), cancel),
                root, DateTimeOffset.Now, progress, token), token);
            if (result is null)
            {
                ReportStatus = "Stopped before any project was checked.";
                return;
            }
            var path = Path.Combine(Path.GetTempPath(), "WpfStudio", "GeneratedSources", "Accessibility", $"XAML accessibility report {DateTime.Now:yyyy-MM-dd HHmmss}.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(result.Markdown), CancellationToken.None);
            ReportMarkdown = result.Markdown;
            ReportPath = path;
            ReportProgress = 1;
            ReportStatus = (result.Cancelled ? "Stopped. " : "") + (result.Findings == 0
                ? $"Nothing found in {Count(result.FilesChecked, "XAML file")}."
                : $"{Count(result.Findings, "finding")} ({Count(result.Warnings, "warning")}) in {Count(result.FilesChecked, "XAML file")}. The report is open; Problems lists them by file.");
            _host.ShowStatus("Accessibility report: " + ReportStatus);
            await _host.OpenDocumentAsync(path);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            ReportStatus = "Stopped before any project was checked.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportStatus = "The report could not be written: " + exception.Message;
        }
        finally
        {
            IsReportRunning = false;
        }
    }

    private bool CanCopyReport() => ReportMarkdown is not null;

    [RelayCommand(CanExecute = nameof(CanCopyReport))]
    private void CopyReport() => _host.ShowStatus(ReportMarkdown is { } markdown && _clipboard.TrySetText(markdown)
        ? "Accessibility report copied as Markdown" : "Another application is using the clipboard. Try again.");

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
