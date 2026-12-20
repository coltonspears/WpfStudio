using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Export;

/// <summary>What an export to Postman or to a <c>.http</c> file does not carry over, in words for the status line.</summary>
public static class ExportNotes
{
    /// <summary>What every export writes and leaves out, whatever its format.</summary>
    public const string AsWritten = "Header values, query, body and non-secret variables are exported as written; typed-in credentials, OAuth tokens and secret variable values were left out.";

    /// <summary>"Exported Shop as a Postman collection. Not carried over: request timeouts. Header values, …".</summary>
    public static string Status(string name, string what, IReadOnlyList<string> leftOut) =>
        $"Exported {name} as {what}." + (leftOut.Count > 0 ? " Not carried over: " + string.Join("; ", leftOut) + "." : "") + " " + AsWritten;

    public static IReadOnlyList<string> Postman(ApiCollection collection, ApiFolder? folder = null)
    {
        var (requests, _) = Scope(collection, folder);
        var notes = new List<string>();
        var notConverted = requests.Sum(request => PostmanScripts.Write(request).Count(line => line.StartsWith(PostmanScripts.NotConverted, StringComparison.Ordinal)));
        if (notConverted > 0) notes.Add($"{Count(notConverted, "test or capture", "tests or captures")} with no Postman equivalent, written as comments");
        AddSettings(notes, collection, requests);
        return notes;
    }

    public static IReadOnlyList<string> Http(ApiCollection collection, ApiFolder? folder = null)
    {
        var (requests, folders) = Scope(collection, folder);
        var notes = new List<string>();
        var tests = requests.Sum(request => request.Tests.Count);
        if (tests > 0) notes.Add(Count(tests, "test", "tests"));
        var offCaptures = requests.Sum(request => request.Captures.Count(capture => !capture.Enabled));
        if (offCaptures > 0) notes.Add(Count(offCaptures, "turned-off capture", "turned-off captures"));
        var variables = collection.Variables.Count(variable => variable.Key.Trim().Length > 0 && (!variable.Enabled || !HttpFile.IsVariableName(variable.Key.Trim())));
        if (variables > 0) notes.Add(Count(variables, "variable that is turned off or whose name the format cannot hold", "variables that are turned off or whose names the format cannot hold"));
        if (requests.Any(request => request.Headers.Concat(request.Query).Concat(request.Form).Any(row => !row.Enabled))) notes.Add("turned-off headers, query and form rows");
        if (requests.Any(request => request.PathParameters.Count > 0)) notes.Add("path parameter rows (their values are written into the address)");
        if (folders.Count > 0) notes.Add("folders (each request's title keeps its folder path)");
        if (collection.Description.Length > 0 || folders.Any(item => item.Description.Length > 0) || requests.Any(request => request.Description.Length > 0)
            || collection.Variables.Concat(requests.SelectMany(request => request.Headers.Concat(request.Query).Concat(request.Form))).Any(row => row.Description.Length > 0))
            notes.Add("descriptions");
        if (requests.Any(request => ApiRequestBuilder.EffectiveAuth(request, collection).Kind == AuthKind.OAuth2)) notes.Add("OAuth 2.0 sign-in settings ({{accessToken}} is written instead)");
        if (requests.Any(request => !request.Settings.VerifyCertificates)) notes.Add("turning off certificate checks");
        AddSettings(notes, collection, requests);
        var bodies = requests.SelectMany(request => new[] { request.Body, request.GraphQLVariables }.Concat(request.Form.Select(row => row.Value))).ToList();
        if (bodies.Exists(body => body.Contains('\r', StringComparison.Ordinal))) notes.Add("Windows line endings in bodies (written as plain line feeds)");
        if (bodies.Exists(body => body.Split('\n').Any(line => line.TrimEnd('\r').StartsWith("###", StringComparison.Ordinal)))) notes.Add("body lines that start with ### exactly (a space is written in front)");
        return notes;
    }

    private static void AddSettings(List<string> notes, ApiCollection collection, List<ApiRequest> requests)
    {
        var defaults = new RequestSettings();
        if (requests.Any(request => request.Settings.TimeoutSeconds != defaults.TimeoutSeconds)) notes.Add("request timeouts");
        if (requests.Any(request => !request.Settings.UseCookies)) notes.Add("the setting to send no cookies");
        if (collection.Proxy.Mode != ProxyOverrideMode.Inherit || requests.Any(request => request.Proxy.Mode != ProxyOverrideMode.Inherit)) notes.Add("proxy settings");
        if (requests.Any(request => request.RequestSchema is not null || request.ResponseSchema is not null)) notes.Add("request and response schemas");
    }

    private static (List<ApiRequest> Requests, List<ApiFolder> Folders) Scope(ApiCollection collection, ApiFolder? folder)
    {
        var requests = new List<ApiRequest>();
        var folders = new List<ApiFolder>();
        void Walk(List<ApiFolder> children, List<ApiRequest> own)
        {
            requests.AddRange(own);
            foreach (var child in children)
            {
                folders.Add(child);
                Walk(child.Folders, child.Requests);
            }
        }
        if (folder is null) Walk(collection.Folders, collection.Requests);
        else Walk(folder.Folders, folder.Requests);
        return (requests, folders);
    }

    private static string Count(int count, string one, string many) => count == 1 ? "1 " + one : $"{count} {many}";
}
