using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Projects.FileNesting;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// How the tree nests related files: off, as Visual Studio does, or with partial-class files as well. Changing it
/// rebuilds the tree from the loaded projects, keeping what was expanded and selected, without loading anything again.
/// </summary>
public sealed partial class SolutionExplorerViewModel
{
    /// <summary>
    /// The nesting of a profile that never chose one. Test assemblies set it before any explorer is built, so that the
    /// trees their tests walk keep the layout those tests were written against.
    /// </summary>
    public static FileNestingMode DefaultNestingMode { get; set; } = FileNestingMode.VisualStudio;

    private FileNestingMode _lastNesting = DefaultNestingMode == FileNestingMode.Off ? FileNestingMode.VisualStudio : DefaultNestingMode;
    /// <summary>Set once a mode was chosen or the saved one was applied: a saved mode no longer replaces it.</summary>
    private bool _nestingSettled;
    private bool _applyingStoredNesting;
    /// <summary>The loose files shown while there is no project model, so a change of nesting can show them again.</summary>
    private (string Root, IReadOnlyList<string> Files)? _looseFiles;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NestRelatedFiles), nameof(IsNestingOff), nameof(IsNestingAsVisualStudio), nameof(IsNestingWithPartialFiles))]
    public partial FileNestingMode NestingMode { get; set; } = DefaultNestingMode;

    public bool IsNestingOff => NestingMode == FileNestingMode.Off;
    public bool IsNestingAsVisualStudio => NestingMode == FileNestingMode.VisualStudio;
    public bool IsNestingWithPartialFiles => NestingMode == FileNestingMode.WithPartialFiles;

    /// <summary>Reads the mode saved by an earlier session; the shell sets it. Read once, when the tree is first built.</summary>
    internal Func<FileNestingMode?>? ReadSavedNesting { get; set; }
    /// <summary>Raised when the mode changes for any reason but applying the saved one, so the shell can save it.</summary>
    internal event Action<FileNestingMode>? NestingChanged;

    /// <summary>Chooses how related files nest, from the explorer's menu or the command palette.</summary>
    [RelayCommand] private void ChooseNesting(FileNestingMode mode)
    {
        NestingMode = mode;
        _host.ReportStatus(FileNestingModes.Status(mode));
    }

    /// <summary>
    /// Selects the node of a file, opening the folders and the files it nests under. A project left out of the tree is
    /// shown for it, and a filter that hides it is cleared.
    /// False when the tree does not show the file.
    /// </summary>
    public bool Reveal(string path)
    {
        if (Patch.Select(path, null)) return true;
        if (ProjectDiscovery.OwningProject(_projects, path) is { } owner && !IsProjectShown(owner.ProjectPath))
        {
            EnsureProjectShown(owner.ProjectPath);
            if (Patch.Select(path, null)) return true;
        }
        if (!IsFiltered) return false;
        Filter = "";
        return Patch.Select(path, null);
    }

    partial void OnNestingModeChanged(FileNestingMode value)
    {
        if (value != FileNestingMode.Off) _lastNesting = value;
        if (_applyingStoredNesting) return;
        _nestingSettled = true;
        NestingChanged?.Invoke(value);
        if (_projects.Count == 0 && _looseFiles is { } loose) ShowFiles(loose.Root, loose.Files);
        else if (_host.WorkspacePath != null) Rebuild(keepState: true);
    }

    /// <summary>Applies the saved mode the first time a tree is built, unless one was chosen since this session began.</summary>
    private void ApplyStoredNesting()
    {
        if (_nestingSettled) return;
        _nestingSettled = true;
        if (ReadSavedNesting?.Invoke() is not { } saved || saved == NestingMode) return;
        _applyingStoredNesting = true;
        try { NestingMode = saved; }
        finally { _applyingStoredNesting = false; }
    }
}
