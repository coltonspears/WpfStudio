using System.Net.Http;
using System.Text;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.Extensions.Tests.Gallery;

public sealed class GalleryFilesTests
{
    private const string Address = "https://gallery.test/icon.png";

    [Fact]
    public async Task ReadAsyncReturnsTheContent()
    {
        var content = await NewFiles(Address, "a picture").ReadAsync(new Uri(Address));

        Assert.Equal("a picture", Encoding.UTF8.GetString(content));
    }

    [Theory]
    [InlineData("http://gallery.test/icon.png")]
    [InlineData("https://gallery.test/other.png")]
    public async Task ReadAsyncRefusesWhatItCantFetchSafely(string address) =>
        await Assert.ThrowsAsync<GalleryException>(() => NewFiles(Address, "a picture").ReadAsync(new Uri(address)));

    private static GalleryFiles NewFiles(string address, string answer) =>
        new(new HttpClient(new CannedHandler(new Dictionary<string, string> { [address] = answer })));
}
