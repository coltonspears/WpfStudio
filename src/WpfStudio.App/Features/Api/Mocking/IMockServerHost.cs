using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// What the parts of the mock server's panel ask of the panel: the saved routes, a question, the status line and what is
/// open in the API client.
/// </summary>
internal interface IMockServerHost : IStatusReporter
{
    /// <summary>
    /// The environment that the API client's requests use.
    /// </summary>
    ApiEnvironment ActiveEnvironment { get; }

    /// <summary>
    /// Reads the saved routes the first time. Later calls wait for that.
    /// </summary>
    Task LoadAsync();

    /// <summary>
    /// Asks a yes or no question.
    /// </summary>
    Task<bool> ConfirmAsync(string title, string message);

    /// <summary>
    /// The response a saved request last received, as a mock can repeat it. Null when its tab isn't open or it wasn't sent.
    /// </summary>
    MockResponse? LastResponseTo(ApiCollection collection, ApiRequest request);
}
