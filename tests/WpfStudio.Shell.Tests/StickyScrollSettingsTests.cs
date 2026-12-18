using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Core.Text.StickyScopes;

namespace WpfStudio.Shell.Tests;

/// <summary>Sticky scroll's settings as the shell, the palette and every editor share them, and the file they are kept in.</summary>
public sealed class StickyScrollSettingsTests
{
    [Fact]
    public Task EditorsTheShellAndThePaletteShareOneSettingThatIsSaved() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        // On a dispatcher thread, so reading the file and the test's own changes take turns as they do in the application.
        var shell = context.Shell;
        // An editor finds the instance through the preferences every editor shares, and it is the shell's.
        Assert.Same(shell.StickyScroll, StickyScrollPreferences.For(shell.Editor));
        Assert.True(shell.StickyScroll.IsEnabled);
        Assert.Equal(StickyScopeList.DefaultRows, shell.StickyScroll.MaximumLines);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], StickyScrollPreferences.LineChoices);

        var palette = (ICommandPaletteHost)shell;
        var hide = Assert.Single(palette.CommandEntries(), entry => entry.Label == "Hide sticky scroll");
        await hide.Execute();
        Assert.False(shell.StickyScroll.IsEnabled);
        Assert.Single(palette.CommandEntries(), entry => entry.Label == "Show sticky scroll");

        shell.StickyScroll.MaximumLines = 3;
        shell.StickyScroll.MaximumLines = 40; // Out of range, as a hand-edited value could be: brought back in.
        Assert.Equal(StickyScopeList.MaximumRows, shell.StickyScroll.MaximumLines);
        shell.StickyScroll.MaximumLines = 3;

        var store = new StickyScrollSettingsStore(Path.Combine(context.Root, "state"));
        var deadline = DateTime.UtcNow.AddSeconds(30);
        StickyScrollSettings saved;
        while ((saved = await store.LoadAsync()) != new StickyScrollSettings { Enabled = false, MaximumLines = 3 } && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.Equal(new StickyScrollSettings { Enabled = false, MaximumLines = 3 }, saved);
    });

    [Fact]
    public Task SavedSettingsAreReadWhenTheShellFirstAsks() => ShellTestContext.OnUiThreadAsync(async context =>
    {
        await new StickyScrollSettingsStore(Path.Combine(context.Root, "state")).SaveAsync(new() { Enabled = false, MaximumLines = 7 });
        var preferences = context.Shell.StickyScroll;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (preferences.MaximumLines != 7 && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.Equal(7, preferences.MaximumLines);
        Assert.False(preferences.IsEnabled);
    });
}
