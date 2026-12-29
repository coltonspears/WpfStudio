namespace WpfStudio.Shell.Tests;

/// <summary>Settings written to a file and taken over from it.</summary>
public sealed class SettingsTransferShellTests
{
    [Fact]
    public async Task ExportedSettingsAreTakenOverOnceConfirmed()
    {
        await using var test = new ShellTestContext();
        await test.Shell.InitializeAsync([]);
        var file = Path.Combine(test.Root, "mine.json");
        test.Shell.Editor.FontSize = 18;
        test.Shell.Editor.WordWrap = true;
        test.Shell.ShowInlayHints = false;
        test.Dialogs.SavePaths.Enqueue(file);
        await test.Shell.ExportSettingsCommand.ExecuteAsync(null);
        Assert.Equal("Exported your settings to mine.json", test.Shell.Status);

        test.Shell.Editor.FontSize = 13;
        test.Shell.Editor.WordWrap = false;
        test.Shell.ShowInlayHints = true;

        // Declined, nothing changes.
        test.Dialogs.OpenPaths.Enqueue(file);
        test.Dialogs.Confirmations.Enqueue(false);
        await test.Shell.ImportSettingsCommand.ExecuteAsync(null);
        Assert.Equal(13, test.Shell.Editor.FontSize);

        test.Dialogs.OpenPaths.Enqueue(file);
        test.Dialogs.Confirmations.Enqueue(true);
        await test.Shell.ImportSettingsCommand.ExecuteAsync(null);
        Assert.Equal(18, test.Shell.Editor.FontSize);
        Assert.True(test.Shell.Editor.WordWrap);
        Assert.False(test.Shell.ShowInlayHints);
        Assert.Empty(test.Dialogs.Errors);

        // Another file is turned away before anything is asked.
        await File.WriteAllTextAsync(file, "{ }");
        test.Dialogs.OpenPaths.Enqueue(file);
        int asked = test.Dialogs.Confirmed.Count;
        await test.Shell.ImportSettingsCommand.ExecuteAsync(null);
        Assert.Equal(asked, test.Dialogs.Confirmed.Count);
        Assert.Contains("holds no exported WpfStudio settings", test.Shell.Status + string.Join(' ', test.Dialogs.Errors), StringComparison.Ordinal);
    }
}
