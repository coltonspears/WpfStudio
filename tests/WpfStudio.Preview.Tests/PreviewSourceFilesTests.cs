using System.IO;
using WpfStudio.Contracts;
using WpfStudio.PreviewHost;

namespace WpfStudio.Preview.Tests;

public sealed class PreviewSourceFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("WpfStudio.PreviewSourceFiles.").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("Theme.xaml", "Theme.xaml")]
    [InlineData("./Fonts/Brand.ttf#Brand Sans", "Fonts/Brand.ttf")]
    [InlineData("/App;component/Fonts/Brand.ttf#Brand", "Fonts/Brand.ttf")]
    [InlineData("My Data.xaml", "My Data.xaml")]
    [InlineData("{d:DesignData Source=My Data.xaml}", "My Data.xaml")]
    [InlineData("{d:DesignData My Data.xaml}", "My Data.xaml")]
    [InlineData("{d:DesignData Customers.xaml}", "Customers.xaml")]
    public async Task AnyWrittenSinceNamedFileChangedIsTrue(string value, string file)
    {
        string path = CreateFile(file);
        var drawn = await DrawAsync();
        Assert.False(IsChangedSince(drawn, value));

        File.SetLastWriteTimeUtc(path, drawn.AddSeconds(5));

        Assert.True(IsChangedSince(drawn, value));
    }

    [Fact]
    public async Task AnyWrittenSinceNamedFileDeletedIsTrue()
    {
        string path = CreateFile("Theme.xaml");
        var drawn = await DrawAsync();
        Assert.False(IsChangedSince(drawn, "Theme.xaml"));

        File.Delete(path);

        Assert.True(IsChangedSince(drawn, "Theme.xaml"));
    }

    [Fact]
    public async Task AnyWrittenSinceFolderOfNamedFileDeletedIsTrue()
    {
        CreateFile("Themes/Dark/Theme.xaml");
        var drawn = await DrawAsync();
        Assert.False(IsChangedSince(drawn, "Themes/Dark/Theme.xaml"));

        Directory.Delete(Path.Combine(_folder, "Themes"), recursive: true);

        Assert.True(IsChangedSince(drawn, "Themes/Dark/Theme.xaml"));
    }

    [Fact]
    public async Task AnyWrittenSinceFileWasNeverThereIsFalse()
    {
        var drawn = await DrawAsync();

        Assert.False(IsChangedSince(drawn, "Themes/Missing.xaml"));
    }

    private string CreateFile(string name)
    {
        string path = Path.Combine(_folder, name);
        new FileInfo(path).Directory?.Create();
        File.WriteAllText(path, "<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'/>");
        return path;
    }

    // The clock that stamps files is a little coarser than the one that is asked.
    private static async Task<DateTime> DrawAsync()
    {
        await Task.Delay(50);
        var drawn = DateTime.UtcNow;
        await Task.Delay(50);
        return drawn;
    }

    private bool IsChangedSince(DateTime drawn, string value)
    {
        string text = $"<Grid Tag=\"{value}\"/>";
        var content = XamlContent.Read(text) ?? throw new InvalidOperationException("The view is not well-formed.");
        var request = new PreviewRequest(Path.Combine(_folder, "View.xaml"), text, 1, ProjectDirectory: _folder);

        return PreviewSourceFiles.AnyWrittenSince(drawn, request, content);
    }
}
