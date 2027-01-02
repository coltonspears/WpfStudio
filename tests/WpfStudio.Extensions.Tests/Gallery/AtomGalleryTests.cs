using System.Net.Http;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.Extensions.Tests.Gallery;

public sealed class AtomGalleryTests
{
    private const string Feed = """
        <feed xmlns="http://www.w3.org/2005/Atom"><title>Team</title>
          <entry><id>team.id</id><title type="text">Team tool</title><summary>Helps</summary><updated>2026-12-31T08:18:24Z</updated>
            <author><name>Ada</name></author><content type="application/octet-stream" src="files/tool.vsix" />
            <Vsix xmlns="http://schemas.microsoft.com/developer/vsx-syndication-schema/2010"><Id>team.id</Id><Version>2.0</Version></Vsix></entry>
          <entry><id>broken</id><title>No package</title></entry>
        </feed>
        """;

    [Fact]
    public async Task ListAsyncReadsTheFeedAndRelativeAddresses()
    {
        var extension = Assert.Single(await NewGallery("https://team.example/feed.xml", Feed).ListAsync());

        Assert.Equal(("team.id", "2.0"), (extension.Id, extension.Version));
        Assert.Equal("https://team.example/files/tool.vsix", extension.Download.AbsoluteUri);
    }

    [Theory]
    [InlineData("<html />", "isn't an extension gallery")]
    [InlineData("nonsense", "can't be read")]
    public async Task ListAsyncOtherContentSaysSo(string content, string expected)
    {
        var error = await Assert.ThrowsAsync<GalleryException>(() => NewGallery("https://team.example/feed.xml", content).ListAsync());

        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("http://team.example/feed.xml", false)]
    [InlineData("http://localhost/feed.xml", true)]
    public async Task ListAsyncWithoutEncryptionWorksOnThisComputerOnly(string address, bool isAllowed)
    {
        var gallery = NewGallery(address, Feed);
        if (isAllowed)
        {
            Assert.Single(await gallery.ListAsync());
        }
        else
        {
            await Assert.ThrowsAsync<GalleryException>(() => gallery.ListAsync());
        }
    }

    private static AtomGallery NewGallery(string address, string content) =>
        new(new HttpClient(new CannedHandler(new Dictionary<string, string> { [address] = content })), "Team", new Uri(address));
}
