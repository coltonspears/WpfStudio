using System.Globalization;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// A request the mock server answered, as the log lists it.
/// </summary>
public sealed class MockLogEntryViewModel(MockLogEntry entry)
{
    /// <summary>
    /// The request as the server recorded it.
    /// </summary>
    public MockLogEntry Entry { get; } = entry;

    /// <summary>
    /// When the request arrived, in this computer's time.
    /// </summary>
    public string Time => Entry.Time.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.CurrentCulture);

    /// <summary>
    /// The HTTP method, or a question mark for a request that could not be read.
    /// </summary>
    public string Method => Entry.Method.Length > 0 ? Entry.Method : "?";

    /// <summary>
    /// The path and query that were asked for.
    /// </summary>
    public string Target => Entry.Target;

    /// <summary>
    /// The route that answered, or why none did.
    /// </summary>
    public string RouteText => Entry.Route ?? Entry.Problem ?? "No route";

    /// <summary>
    /// The status that was sent, by number and name.
    /// </summary>
    public string StatusText => MockStatusCodes.Label(Entry.StatusCode);

    /// <summary>
    /// How long the answer took.
    /// </summary>
    public string DurationText => Entry.DurationMilliseconds.ToString("N0", CultureInfo.CurrentCulture) + " ms";

    /// <summary>
    /// The colour of the status, by the name its brush is looked up with.
    /// </summary>
    public string Tone => Entry.StatusCode switch
    {
        >= 200 and < 300 => "Success",
        >= 300 and < 400 => "Redirect",
        >= 400 and < 500 => "ClientError",
        _                => "ServerError",
    };

    /// <summary>
    /// The headers of the request.
    /// </summary>
    public IReadOnlyList<KeyValue> Headers => Entry.Headers;

    /// <summary>
    /// The request's body, with a note at the end when only its start was kept.
    /// </summary>
    public string Body
    {
        get
        {
            if (Entry.BodyLength == 0)
            {
                return "";
            }

            if (Entry.BodyLength <= Entry.Body.Length)
            {
                return Entry.Body;
            }

            var note = $"(The first {Entry.Body.Length:N0} characters of {Entry.BodyLength:N0} bytes.)";

            return Entry.Body + Environment.NewLine + Environment.NewLine + note;
        }
    }

    /// <summary>
    /// How long the body is, in words.
    /// </summary>
    public string BodySummary => Entry.BodyLength == 0
        ? "No body"
        : Entry.BodyLength.ToString("N0", CultureInfo.CurrentCulture) + " bytes";
}
