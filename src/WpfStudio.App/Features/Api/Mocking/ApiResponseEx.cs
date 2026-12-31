using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Turns a response that was received into one that the mock server can send.
/// </summary>
internal static class ApiResponseEx
{
    /// <summary>
    /// The same status, content type and body, under a name that says where they came from.
    /// </summary>
    public static MockResponse ToMock(this ApiResponse response)
    {
        var contentType = response.Headers.FirstOrDefault(IsContentType)?.Value;

        return new MockResponse
        {
            Name = "Last response",
            StatusCode = response.StatusCode,
            ContentType = contentType ?? response.MediaType ?? "",
            Body = response.Text,
        };
    }

    private static bool IsContentType(KeyValue header) =>
        header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase);
}
