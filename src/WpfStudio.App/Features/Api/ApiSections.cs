namespace WpfStudio.App.Features.Api;

/// <summary>
/// The sections of a request and of its response that code shows by itself, by the names their buttons use.
/// </summary>
public static class ApiSections
{
    /// <summary>
    /// The request's query and path parameters.
    /// </summary>
    public const string Params = "Params";

    /// <summary>
    /// The body of the request, and of the response.
    /// </summary>
    public const string Body = "Body";

    /// <summary>
    /// The request's tests and captures, and how they went on the response.
    /// </summary>
    public const string Tests = "Tests";

    /// <summary>
    /// The responses kept from earlier sends.
    /// </summary>
    public const string History = "History";

    /// <summary>
    /// The messages of a live connection or event stream.
    /// </summary>
    public const string Stream = "Stream";
}
