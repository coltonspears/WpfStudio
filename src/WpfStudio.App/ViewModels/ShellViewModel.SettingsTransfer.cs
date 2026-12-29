using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core;
using WpfStudio.Core.IO;

namespace WpfStudio.App.ViewModels;

/// <summary>Writes the settings to a file and takes them over from one, for another computer or a colleague.</summary>
public sealed partial class ShellViewModel
{
    private const string SettingsFiles = "WpfStudio settings (*.wpfstudio-settings.json)|*.wpfstudio-settings.json|JSON files (*.json)|*.json";

    [RelayCommand]
    private Task ExportSettingsAsync() => GuardAsync(async () =>
    {
        if (await _files.SaveFileAsync("Export settings", SettingsFiles, "my.wpfstudio-settings.json") is not { } path) return;
        await File.WriteAllTextAsync(path, SettingsTransfer.Export(CurrentSettings()), _lifetime.Token);
        Status = $"Exported your settings to {Path.GetFileName(path)}";
    });

    [RelayCommand]
    private Task ImportSettingsAsync() => GuardAsync(async () =>
    {
        if (await _files.OpenFileAsync("Import settings", SettingsFiles) is not { } path) return;
        var imported = SettingsTransfer.Import(await SharedFile.ReadAllTextAsync(path, _lifetime.Token), CurrentSettings());
        if (!await _dialogs.ConfirmAsync("Import settings", $"Replace your settings with those in {Path.GetFileName(path)}?\n\n"
            + "This changes the theme, the text editor, code assist, saving and debugging. Your recent solutions, proxy, symbol folders and keyboard shortcuts stay as they are."))
            return;
        ApplySettings(imported);
        await SaveSettingsAsync();
        Status = $"Imported the settings in {Path.GetFileName(path)}";
    });

    /// <summary>Shows and uses the settings of a file, at start-up and after an import.</summary>
    private void ApplySettings(StudioSettings settings)
    {
        ThemeName = settings.Theme;
        ShowInlayHints = settings.ShowInlayHints;
        ShowInlineBlame = settings.ShowInlineBlame;
        ShowCodeLens = settings.ShowCodeLens;
        ExternalChanges.AutoReloadUnchangedFiles = settings.AutoReloadUnchangedFiles;
        ShowQuickInfo = settings.ShowQuickInfo;
        Explorer.NestRelatedFiles = settings.NestRelatedFiles;
        OutputLogs.WordWrap = settings.WrapOutput;
        Explorer.TracksActiveFile = settings.TrackActiveFile;
        Explorer.ShowsFolder = settings.ShowFolderInExplorer;
        _cloneFolder = settings.CloneFolder;
        Editor.Load(settings.Editor);
        CodeAssist.Load(settings.CodeAssist);
        LoadDebuggingSettings(settings.Debugging);
        Network.Load(settings.Network ?? new());
        Symbols.Load(settings.Symbols ?? new());
        Configuration = settings.Configuration;
        ReopenLastWorkspace = settings.ReopenLastWorkspace;
    }

    private StudioSettings CurrentSettings() => new()
    {
        RecentWorkspaces = RecentWorkspaces.ToList(),
        OpenDocuments = OpenTabs.Select(tab => tab.ContentId).ToList(),
        WorkspacePath = Workspace?.Path,
        ReopenLastWorkspace = ReopenLastWorkspace,
        Configuration = Configuration,
        StartupProject = StartupProject?.ProjectPath,
        Theme = ThemeName,
        ShowInlayHints = ShowInlayHints,
        ShowInlineBlame = ShowInlineBlame,
        ShowCodeLens = ShowCodeLens,
        AutoReloadUnchangedFiles = ExternalChanges.AutoReloadUnchangedFiles,
        ShowQuickInfo = ShowQuickInfo,
        NestRelatedFiles = Explorer.NestRelatedFiles,
        WrapOutput = OutputLogs.WordWrap,
        TrackActiveFile = Explorer.TracksActiveFile,
        ShowFolderInExplorer = Explorer.ShowsFolder,
        CloneFolder = _cloneFolder,
        Editor = Editor.ToSettings(),
        CodeAssist = CodeAssist.ToSettings(),
        Debugging = DebuggingSettings(),
        Network = Network.ToSettings(),
        Symbols = Symbols.ToSettings()
    };
}
