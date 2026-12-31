using WpfStudio.Core.Net;

namespace WpfStudio.Core.Tests;

public sealed class SettingsTransferTests
{
    [Fact]
    public void WhatBelongsToThisComputerStaysHere()
    {
        var theirs = new StudioSettings
        {
            Theme = "Light",
            RecentWorkspaces = [@"C:\Secret\Plan.sln"],
            CloneFolder = @"C:\Secret",
            Network = new NetworkSettings
            {
                ProxyUserName = "someone",
                ProtectedProxyPassword = "protected"
            },
            Editor = new EditorSettings
            {
                FontSize = 17,
                WordWrap = true
            },
            Debugging = new DebuggingSettings
            {
                JustMyCode = false
            }
        };
        var file = SettingsTransfer.Export(theirs);
        Assert.DoesNotContain("Secret", file, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", file, StringComparison.Ordinal);
        Assert.DoesNotContain("protected", file, StringComparison.Ordinal);

        var mine = new StudioSettings
        {
            RecentWorkspaces = [@"D:\Mine.sln"],
            CloneFolder = @"D:\",
            Network = new NetworkSettings
            {
                ProxyAddress = "proxy:8080"
            }
        };
        var imported = SettingsTransfer.Import(file, mine);
        Assert.Equal("Light", imported.Theme);
        Assert.Equal(17, imported.Editor.FontSize);
        Assert.True(imported.Editor.WordWrap);
        Assert.False(imported.Debugging.JustMyCode);
        Assert.Equal(mine.RecentWorkspaces, imported.RecentWorkspaces);
        Assert.Equal(mine.CloneFolder, imported.CloneFolder);
        Assert.Equal(mine.Network, imported.Network);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{ \"name\": \"package\" }")]
    [InlineData("{ \"Format\": \"WpfStudio settings\", \"Settings\": { \"Editor\": 3 } }")]
    [InlineData("{ \"Format\": 3, \"Settings\": { } }")]
    public void AnotherFileIsTurnedAway(string text) => Assert.Throws<InvalidDataException>(() => SettingsTransfer.Import(text, new()));

    [Fact]
    public void APartThatIsMissingGetsItsDefaults()
    {
        var imported = SettingsTransfer.Import("{ \"Format\": \"WpfStudio settings\", \"Settings\": { \"Theme\": \"Blue\", \"Editor\": null } }", new());
        Assert.Equal("Dark", imported.Theme);
        Assert.Equal(new EditorSettings().FontSize, imported.Editor.FontSize);
    }
}
