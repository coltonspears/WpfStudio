using WpfStudio.App.Features.Updates;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;

namespace WpfStudio.App.Tests;

public sealed class NamesAndNotesTests
{
    [Theory]
    [InlineData("Contracts", "Contracts.csproj", "Contracts", null)]
    [InlineData("Contracts(net10.0)", "Contracts.csproj", "Contracts", "net10.0")]
    [InlineData("Contracts (net48)", "Contracts.csproj", "Contracts", "net48")]
    [InlineData("Tools (old)", "Tools (old).csproj", "Tools (old)", null)]
    [InlineData("Tools (old)(net10.0)", "Tools (old).csproj", "Tools (old)", "net10.0")]
    [InlineData("(net10.0)", "Contracts.csproj", "(net10.0)", null)]
    public void AProjectIsNamedApartFromItsFramework(string name, string file, string shown, string? framework)
    {
        var project = new WorkspaceProject("id", name, @"C:\Code\" + file, "net10.0", null, false, []);
        Assert.Equal((shown, framework), ProjectNames.Shown(project));
    }

    [Fact]
    public void ANoteIsFoundByWordsFromItsTitleAndTextTogether()
    {
        ReleaseNote[] notes =
        [
            new("2026-01-02", "Faster start", ["The window opens sooner.", "Less memory is used."]),
            new("2026-01-01", "Terminal", ["Copy with Ctrl+C."])
        ];
        Assert.Same(notes, WhatsNewViewModel.Find(notes, "  "));
        Assert.Equal([notes[0]], WhatsNewViewModel.Find(notes, "MEMORY faster"));
        Assert.Equal([notes[1]], WhatsNewViewModel.Find(notes, "ctrl+c"));
        Assert.Empty(WhatsNewViewModel.Find(notes, "terminal memory"));
    }
}
