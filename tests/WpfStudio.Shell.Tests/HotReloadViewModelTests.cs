using WpfStudio.App.Features.HotReload;
using WpfStudio.App.Services;
using WpfStudio.Core.Run;

namespace WpfStudio.Shell.Tests;

/// <summary>The Hot Reload chip and banner as the coordinator drives them: a run, a restart it asks for, and its end.</summary>
public sealed class HotReloadViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 14, 2, 11, TimeSpan.Zero);

    private static void Feed(HotReloadViewModel model, params string[] lines)
    {
        foreach (var line in lines) model.Accept(DotnetWatchOutput.Classify(line), Now);
    }

    [Fact]
    public void TheChipFollowsTheRunAndTheTooltipSaysEditsMustBeSaved()
    {
        var model = new HotReloadViewModel(new EditorPreferences(new FontCatalog()) { AutoSave = false });
        Assert.False(model.IsRunning);
        model.Begin("CounterApp");
        Assert.True(model.IsRunning);
        Assert.Equal("Hot Reload: starting", model.Chip);
        Feed(model, "dotnet watch : Hot reload enabled. For a list of supported edits, see https://aka.ms/dotnet/hot-reload.", "dotnet watch : Waiting for changes");
        Assert.Equal("Hot Reload: watching", model.Chip);
        Feed(model, "dotnet watch : File updated: ./MainViewModel.cs", "dotnet watch : C# and Razor changes applied in 93ms.");
        Assert.StartsWith("Hot Reload: applied ", model.Chip, StringComparison.Ordinal);
        Assert.Contains("CounterApp runs under dotnet watch", model.ChipToolTip, StringComparison.Ordinal);
        Assert.Contains("Ctrl+S", model.ChipToolTip, StringComparison.Ordinal);
        Assert.Contains("Save automatically", model.ChipToolTip, StringComparison.Ordinal);
        Assert.Contains(HotReloadViewModel.XamlLimit, model.ChipToolTip, StringComparison.Ordinal);
        Assert.False(model.HasBanner);
    }

    [Fact]
    public void WithAutoSaveOnTheHintNamesItsDelay()
    {
        var model = new HotReloadViewModel(new EditorPreferences(new FontCatalog()) { AutoSave = true, AutoSaveDelaySeconds = 5 });
        Assert.Contains("auto save saves them 5 s after you stop typing", model.SaveHint, StringComparison.Ordinal);
    }

    [Fact]
    public void RestartCancelsTheCurrentWatchAndDismissHidesTheBanner()
    {
        var model = new HotReloadViewModel(new EditorPreferences(new FontCatalog()));
        model.Begin("CounterApp");
        Assert.False(model.RestartCommand.CanExecute(null));
        using var restart = new CancellationTokenSource();
        model.SetRestart(restart);
        Assert.True(model.RestartCommand.CanExecute(null));

        Feed(model, "dotnet watch ❌ [CounterApp (net10.0-windows)] Exited with error code 1", "dotnet watch ⏳ Waiting for a file to change before restarting ...");
        Assert.True(model.HasBanner);
        Assert.Equal("The app exited with code 1. Save a change to start it again, or restart it now.", model.Banner);
        model.DismissCommand.Execute(null);
        Assert.False(model.HasBanner);

        Feed(model, "dotnet watch ⌚ Waiting for changes", "dotnet watch 🔥 Hot reload suspended. To continue hot reload, press \"Ctrl + R\".");
        Assert.True(model.HasBanner);
        Assert.Equal("Hot Reload: restart needed", model.Chip);
        model.RestartCommand.Execute(null);
        Assert.True(restart.IsCancellationRequested);
        Assert.False(model.HasBanner);
        Assert.Equal("Hot Reload: restarting", model.Chip);

        model.SetRestart(null);
        model.Restarted();
        Assert.Equal("Hot Reload: starting", model.Chip);
        model.End();
        Assert.False(model.IsRunning);
        Assert.False(model.RestartCommand.CanExecute(null));
        // Output that arrives after the run ended changes nothing.
        Feed(model, "dotnet watch ⌚ Waiting for changes");
        Assert.Equal("", model.Chip);
    }
}
