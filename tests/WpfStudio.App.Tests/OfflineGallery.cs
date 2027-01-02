using System.Net;
using System.Net.Http;

namespace WpfStudio.App.Tests;

/// <summary>
/// Answers in place of the Open VSIX Gallery, so that no test asks the real one.
/// </summary>
internal sealed class OfflineGallery : HttpMessageHandler
{
    private const string List = """
        [{
          "id": "Sample.1234",
          "name": "Sample",
          "description": "An extension that isn't there",
          "author": "Somebody",
          "version": "1.0",
          "datePublished": "2027-01-01T00:00:00Z",
          "detailsLink": "/extension/Sample.1234",
          "downloadLink": "/extensions/Sample.1234/Sample.vsix"
        }]
        """;

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(request.RequestUri?.AbsolutePath == "/api"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(List) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
}
