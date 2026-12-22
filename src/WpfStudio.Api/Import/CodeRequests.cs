using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Import;

/// <summary>Requests made from calls and endpoints found in the solution's code, and adding them to a collection once.</summary>
public static class CodeRequests
{
    public const string BaseUrlVariable = "baseUrl";

    /// <summary>
    /// A request for a method and address template as the code search reports it: <c>{{variables}}</c> where the code
    /// interpolates values, <c>{name}</c> path parameters where a route has them, and the query split into rows.
    /// </summary>
    public static ApiRequest Create(string method, string url, string name, CodeLink? code)
    {
        var (address, query) = RequestUrl.Split(url);
        return new ApiRequest
        {
            Name = name.Trim().Length > 0 ? name.Trim() : method + " " + url,
            Method = method.Trim().Length == 0 ? "GET" : method.Trim().ToUpperInvariant(),
            Url = address,
            Query = query,
            PathParameters = RequestUrl.SynchronizePathParameters(address, []),
            Code = code,
        };
    }

    /// <summary>
    /// Adds the requests the collection does not have yet, comparing method and address with variables, path parameter
    /// names and letter case set aside, and returns how many were added. A collection that is given requests using
    /// <c>{{baseUrl}}</c> and has no such variable gets one, for the person to fill in.
    /// </summary>
    public static int AddMissing(ApiCollection collection, IEnumerable<ApiRequest> requests, string defaultBaseUrl = "https://localhost:5001")
    {
        var known = collection.AllRequests().Select(entry => Key(entry.Request.Method, RequestUrl.Compose(entry.Request.Url, entry.Request.Query))).ToHashSet(StringComparer.Ordinal);
        var added = 0;
        foreach (var request in requests)
        {
            if (!known.Add(Key(request.Method, RequestUrl.Compose(request.Url, request.Query)))) continue;
            collection.Requests.Add(request);
            added++;
        }
        if (added > 0 && collection.Requests.Any(request => request.Url.Contains("{{" + BaseUrlVariable + "}}", StringComparison.Ordinal))
            && !collection.Variables.Exists(variable => variable.Key.Trim() == BaseUrlVariable))
            collection.Variables.Add(new KeyValue(BaseUrlVariable, defaultBaseUrl) { Description = "The server the requests found in code go to" });
        return added;
    }

    /// <summary>The method and address compared when deciding whether a collection already has a request.</summary>
    public static string Key(string method, string url)
    {
        var text = url.Trim().TrimEnd('/');
        var builder = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            // {{anything}} and {anything} are one placeholder whatever their names: the code and a hand-made request name them differently.
            if (text[i] == '{')
            {
                var doubled = i + 1 < text.Length && text[i + 1] == '{';
                var end = text.IndexOf(doubled ? "}}" : "}", i, StringComparison.Ordinal);
                if (end > i)
                {
                    builder.Append(doubled ? "{{}}" : "{}");
                    i = end + (doubled ? 1 : 0);
                    continue;
                }
            }
            if (text[i] == ':' && i > 0 && text[i - 1] == '/')
            {
                var end = i + 1;
                while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_')) end++;
                if (end > i + 1)
                {
                    builder.Append("{}");
                    i = end - 1;
                    continue;
                }
            }
            builder.Append(char.ToLowerInvariant(text[i]));
        }
        return method.Trim().ToUpperInvariant() + " " + builder;
    }
}
