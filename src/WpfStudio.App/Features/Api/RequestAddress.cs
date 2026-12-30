using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// What the address bar's text means for a request: its address without the query, and the rows of the two parameter tables.
/// </summary>
internal sealed record RequestAddress(string Address, IReadOnlyList<KeyValue> Query, IReadOnlyList<KeyValue> PathParameters)
{
    /// <summary>
    /// Reads the address bar as typed. Its query replaces the enabled rows, which keep their descriptions by name; disabled
    /// rows are not in the address, so they stay, after the rest.
    /// </summary>
    public static RequestAddress Read(string text, IReadOnlyList<KeyValue> query, IReadOnlyList<KeyValue> pathParameters)
    {
        var (address, typed) = RequestUrl.Split(text);
        foreach (var row in typed)
        {
            row.Description = query.FirstOrDefault(old => old.Enabled && old.Key == row.Key)?.Description ?? "";
        }

        return new RequestAddress(
            address,
            [.. typed, .. query.Where(row => !row.Enabled)],
            RequestUrl.SynchronizePathParameters(address, pathParameters));
    }
}
