using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Threading;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The settings window's pages, editor preferences and the file behaviours they control: automatic saving and
/// tidying whitespace when saving. Changes are saved shortly after they are made, not only on exit.
/// </summary>
public sealed partial class ShellViewModel
{
    public const string AppearancePage = "Appearance", EditorPage = "Editor", IntelligencePage = "Intelligence",
        FilesPage = "Files", DebuggingPage = "Debugging", SymbolsPage = "Symbols", NetworkPage = "Network", AgentsPage = "Agents",
        McpServerPage = "McpServer", McpAccessPage = "McpAccess", McpToolsPage = "McpTools", McpActivityPage = "McpActivity", ExperimentalPage = "Experimental", ExtensionsPage = "Extensions", ShortcutsPage = "Shortcuts";
    // What the settings search finds on the pages that are built only when they are first shown.
    public static IReadOnlyList<string> McpToolTopics { get; } = ["What agents can ask of WpfStudio", "Trace folder"];
    public static IReadOnlyList<string> ExperimentalTopics { get; } = ["Code Assist", "Member ranking model", "Line suggestions", "Line suggestion model"];
    public static IReadOnlyList<string> ShortcutTopics { get; } = ["Change a keyboard shortcut", "Import and export shortcuts"];
    private SerialDebouncedWork? _settingsSave;

    public EditorPreferences Editor { get; }
    public CodeAssistPreferences CodeAssist { get; }
    /// <summary>The proxy for the API client, the DevOps workbench and runtime downloads.</summary>
    public NetworkPreferences Network { get; }
    /// <summary>The folders searched for assemblies a project's own output and references do not provide; the XAML designer searches them.</summary>
    public SymbolPreferences Symbols { get; }
    [ObservableProperty] public partial string SettingsPage { get; set; } = AppearancePage;
    partial void OnSettingsPageChanged(string value) => RefreshShownSettingsPage();
    /// <summary>Two pages read something when they come into view.</summary>
    private void RefreshShownSettingsPage()
    {
        if (!IsSettingsOpen) return;
        // Marks the folders that are gone as of now: a drive may have been plugged in since the page was last shown.
        if (SettingsPage == SymbolsPage) Symbols.RefreshAsync().Forget(ReportBackgroundFault);
        if (SettingsPage == McpToolsPage) Agents.ListToolsAsync().Forget(ReportBackgroundFault);
    }
    [ObservableProperty] public partial bool ShowQuickInfo { get; set; } = true;
    partial void OnShowQuickInfoChanged(bool value) { foreach (var document in Documents) document.ShowQuickInfo = value; ScheduleSettingsSave(); }
    partial void OnShowInlayHintsChanged(bool oldValue, bool newValue) => ScheduleSettingsSave();
    partial void OnShowCodeLensChanged(bool oldValue, bool newValue) => ScheduleSettingsSave();
    partial void OnShowInlineBlameChanged(bool oldValue, bool newValue) => ScheduleSettingsSave();
    /// <summary>Settings › Files and saving › Start-up: open the last solution when WpfStudio starts, instead of the Start page.</summary>
    [ObservableProperty]
    public partial bool ReopenLastWorkspace { get; set; }
    partial void OnReopenLastWorkspaceChanged(bool value) => ScheduleSettingsSave();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Shortcuts))] public partial string ShortcutFilter { get; set; } = "";

    /// <summary>Commands with a keyboard shortcut, filtered by name, menu or keys.</summary>
    public IReadOnlyList<PaletteEntry> Shortcuts
    {
        get
        {
            var filter = ShortcutFilter.Trim();
            return CommandEntries().Concat(EditorShortcuts()).Where(entry => entry.HasShortcut)
                .Where(entry => filter.Length == 0 || entry.Label.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                    || entry.Category.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || entry.Shortcut.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(entry => (entry.Label, entry.Shortcut)).OrderBy(entry => entry.Category).ThenBy(entry => entry.Label).ToArray();
        }
    }

    // Keys handled inside the code editor rather than by shell commands.
    private static IEnumerable<PaletteEntry> EditorShortcuts()
    {
        static PaletteEntry Key(string label, string keys) => new(label, "", () => Task.CompletedTask, "Editor", keys);
        yield return Key("Show completions", "Ctrl+Space");
        yield return Key("Quick fixes and refactorings", "Ctrl+.");
        yield return Key("Go to definition", "F12");
        yield return Key("Go to definition with the mouse", "Ctrl+Click");
        yield return Key("Expand a snippet", "Tab");
        yield return Key("Find in file", "Ctrl+F");
        yield return Key("Replace in file", "Ctrl+H");
        yield return Key("Show the signature of the call at the caret", "Ctrl+Shift+Space");
        yield return Key("Duplicate the line or selection", "Ctrl+D");
        yield return Key("Delete the line", "Ctrl+Shift+K");
        yield return Key("Move lines up", "Alt+Up");
        yield return Key("Move lines down", "Alt+Down");
        yield return Key("Comment or uncomment lines", "Ctrl+/");
        yield return Key("Switch between the text and preview of a Markdown or CSV file", "Ctrl+Shift+V");
        yield return Key("Open a line below", "Ctrl+Enter");
        yield return Key("Open a line above", "Ctrl+Shift+Enter");
    }

    [RelayCommand] private void ShowSettingsPage(string? page) { if (!string.IsNullOrEmpty(page)) SettingsPage = page; }

    private void InitializeSettings()
    {
        _settingsSave = new(_lifetime.Token);
        Editor.PropertyChanged += EditorPreferenceChanged;
        CodeAssist.PropertyChanged += CodeAssistPreferenceChanged;
        Network.Changed += ScheduleSettingsSave;
        Symbols.Changed += ScheduleSettingsSave;
        InitializeXamlHotReload();
        Debugger.PropertyChanged += DebuggerPreferenceChanged;
        InitializeFormatting();
    }
    private void DisposeSettings()
    {
        Editor.PropertyChanged -= EditorPreferenceChanged;
        CodeAssist.PropertyChanged -= CodeAssistPreferenceChanged;
        Network.Changed -= ScheduleSettingsSave;
        Symbols.Changed -= ScheduleSettingsSave;
        Debugger.PropertyChanged -= DebuggerPreferenceChanged;
        DisposeFormatting();
        _settingsSave?.Dispose(); _settingsSave = null;
    }
    private void CodeAssistPreferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(CodeAssistPreferences.Status)) ScheduleSettingsSave();
    }
    private void DebuggerPreferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(Debugger.JustMyCode) or nameof(Debugger.StepFiltering) or nameof(Debugger.StopAtEntry) or nameof(Debugger.ShowExternalCode)) ScheduleSettingsSave();
    }
    private void LoadDebuggingSettings(WpfStudio.Core.DebuggingSettings settings)
    {
        Debugger.JustMyCode = settings.JustMyCode;
        Debugger.StepFiltering = settings.StepFiltering;
        Debugger.StopAtEntry = settings.StopAtEntry;
        Debugger.ShowExternalCode = settings.ShowExternalCode;
        LiveInspection.XamlHotReload = settings.XamlHotReload;
        BuildBeforeRun = Enum.IsDefined(settings.BuildBeforeRun) ? settings.BuildBeforeRun : default;
    }
    private WpfStudio.Core.DebuggingSettings DebuggingSettings() => new() { JustMyCode = Debugger.JustMyCode, StepFiltering = Debugger.StepFiltering, StopAtEntry = Debugger.StopAtEntry, ShowExternalCode = Debugger.ShowExternalCode, BuildBeforeRun = BuildBeforeRun, XamlHotReload = LiveInspection.XamlHotReload };
    private void EditorPreferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        ScheduleSettingsSave();
        if (args.PropertyName is nameof(EditorPreferences.FontFamily) or nameof(EditorPreferences.FontSize)) _terminalLookChanged?.Invoke();
        // Turned on while the project model is already out of date: there is no later change to wait for.
        if (args.PropertyName == nameof(EditorPreferences.AutoRefreshProject) && _initialized && XamlAnalysis.ProjectReloadRequired)
        {
            RefreshXamlContexts();
            ScheduleProjectModelRefresh();
        }
    }

    // Settings are written after a short pause, so dragging through font sizes writes once.
    private void ScheduleSettingsSave()
    {
        if (!_initialized || _disposed) return;
        (_settingsSave ??= new(_lifetime.Token)).ScheduleAsync(TimeSpan.FromMilliseconds(600), token => _dispatcher.Post(() =>
        {
            if (token.IsCancellationRequested || _disposed) return;
            _ = GuardAsync(SaveSettingsAsync);
        })).Forget();
    }
}
