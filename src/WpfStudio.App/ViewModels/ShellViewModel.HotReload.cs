using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.HotReload;

namespace WpfStudio.App.ViewModels;

/// <summary>The shell's Run with Hot Reload: the command, its Stop, and the chip and banner the run toolbar shows.</summary>
public sealed partial class ShellViewModel
{
    private HotReloadViewModel? _hotReload;
    /// <summary>A few fields until a run starts; made when the run toolbar first binds it.</summary>
    public HotReloadViewModel HotReload => _hotReload ??= new(Editor);

    /// <summary>
    /// Debug > Run with Hot Reload (Alt+F10). Not tied to <see cref="CanRunWorkspaceOperation"/>: the gate refuses it while
    /// another operation runs and the status says so.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true)]
    private Task RunWithHotReloadAsync(CancellationToken cancel) => BuildAndLaunch.RunWithHotReloadAsync(HotReload, cancel);

    /// <summary>Ends dotnet watch and the app. Shift+F5 does this while Hot Reload runs and the debugger does not.</summary>
    [RelayCommand]
    private void StopHotReload()
    {
        if (!HotReload.IsRunning) return;
        WorkspaceLifecycle.Cancel();
        Status = "Stopping Hot Reload…";
    }
}
