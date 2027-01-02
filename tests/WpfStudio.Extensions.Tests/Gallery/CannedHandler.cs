using System.Net;
using System.Net.Http;

namespace WpfStudio.Extensions.Tests.Gallery;

/// <summary>
/// Answers requests with what a test gives it.
/// </summary>
internal sealed class CannedHandler(Dictionary<string, string> answers) : HttpMessageHandler
{
    public List<string> Asked { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var address = request.RequestUri?.AbsoluteUri ?? "";
        Asked.Add(address);

        return Task.FromResult(answers.TryGetValue(address, out var answer)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
