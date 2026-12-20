using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Core.Run;

namespace WpfStudio.App.Features.HotReload;

/// <summary>
/// The status chip and restart banner of Run with Hot Reload. The run itself belongs to the build and launch coordinator,
/// which feeds this the classified dotnet watch output on the UI thread and hands it the means to restart.
/// </summary>
public sealed partial class HotReloadViewModel(EditorPreferences editor) : ObservableObject
{
    private HotReloadSession _session = new();
    private CancellationTokenSource? _restart;
    private string _project = "";

    /// <summary>True from the start of a run until dotnet watch has ended.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial string Chip { get; private set; } = "";

    [ObservableProperty]
    public partial string ChipToolTip { get; private set; } = "";

    /// <summary>Why the app should be restarted, while that question is open; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner))]
    public partial string? Banner { get; private set; }

    public bool HasBanner => Banner is not null;

    /// <summary>What decides when an edit reaches the app: it has to be saved, by hand or by auto save.</summary>
    public string SaveHint => editor.AutoSave
        ? $"Edits reach the app when they are saved: auto save saves them {editor.AutoSaveDelaySeconds} s after you stop typing."
        : "Edits reach the app when you save them (Ctrl+S). To apply them as you type, turn on Save automatically in Settings > Files and saving.";

    /// <summary>dotnet watch applies C# edits; a XAML page is compiled into the app when it is built, so its edits wait for a restart.</summary>
    public const string XamlLimit = "XAML edits are not hot reloaded: restart the app to see them.";

    internal void Begin(string project)
    {
        _project = project;
        _session = new();
        IsRunning = true;
        Refresh();
    }

    internal void Accept(DotnetWatchLine line, DateTimeOffset now)
    {
        if (IsRunning && _session.Apply(line, now)) Refresh();
    }

    /// <summary>The source whose cancellation ends the current dotnet watch so that the coordinator starts it again; null between runs.</summary>
    internal void SetRestart(CancellationTokenSource? restart)
    {
        _restart = restart;
        RestartCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The coordinator is starting dotnet watch again after <see cref="RestartCommand"/>.</summary>
    internal void Restarted()
    {
        _session = new();
        Refresh();
    }

    internal void End()
    {
        IsRunning = false;
        Banner = null;
        Chip = "";
        ChipToolTip = "";
        SetRestart(null);
    }

    private bool CanRestart() => _restart is not null;

    /// <summary>Ends the app and dotnet watch, then starts them again: dotnet watch takes its own restart key only from a console.</summary>
    [RelayCommand(CanExecute = nameof(CanRestart))]
    private void Restart()
    {
        if (_restart is not { } restart) return;
        _session.Dismiss();
        Banner = null;
        Chip = "Hot Reload: restarting";
        restart.Cancel();
    }

    [RelayCommand]
    private void Dismiss()
    {
        _session.Dismiss();
        Refresh();
    }

    private void Refresh()
    {
        Chip = _session.Chip;
        Banner = _session.Banner;
        var detail = _session.Detail is { Length: > 0 } reason ? Environment.NewLine + Environment.NewLine + reason : "";
        ChipToolTip = $"{_project} runs under dotnet watch, which applies saved C# changes without restarting it. {SaveHint} {XamlLimit}{detail}";
    }
}
