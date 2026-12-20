using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.History;

/// <summary>Turns responses into history entries and keeps a request's history within its bounds.</summary>
public static class ResponseHistory
{
    /// <summary>How many responses a request keeps besides its examples.</summary>
    public const int DefaultLimit = 20;
    /// <summary>How many examples a request can keep; they are never trimmed, so they are bounded on their own.</summary>
    public const int MaxExamples = 10;
    /// <summary>The longest body kept, in characters. A longer one is kept up to here and marked.</summary>
    public const int MaxBodyCharacters = 128 * 1024;
    private const string Hidden = "<hidden>";

    /// <summary>
    /// The entry for a response. The request is described as "Copy as" describes it without credentials: sign-in values
    /// and secret variables are placeholders. <paramref name="redact"/> puts <c>{{name}}</c> back where a secret
    /// variable's value appears in the body or headers, such as a token the response handed out and a capture stored.
    /// </summary>
    public static ResponseRecord Record(ApiResponse response, ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, Func<string, string>? redact = null)
    {
        redact ??= static text => text;
        var record = new ResponseRecord
        {
            StatusCode = response.StatusCode,
            ReasonPhrase = response.ReasonPhrase,
            HttpVersion = response.HttpVersion,
            ElapsedMilliseconds = response.ElapsedMilliseconds,
            SizeBytes = response.Body.LongLength,
            MediaType = response.MediaType,
            Headers = response.Headers.Select(header => new KeyValue(header.Key, redact(MaskHeader(header.Key, header.Value)))).ToList(),
            Request = Describe(request, collection, environment),
        };
        if (IsBinary(response.MediaType, response.Body)) record.BodyNote = $"A binary body of {response.Body.LongLength:N0} bytes, not kept.";
        else
        {
            var text = redact(response.Text);
            if (text.Length > MaxBodyCharacters)
            {
                text = text[..MaxBodyCharacters];
                record.BodyNote = $"Only the first {MaxBodyCharacters / 1024} KB of the body were kept.";
            }
            else if (response.Truncated) record.BodyNote = "The body was longer than the client reads; only its start was received.";
            record.Body = text;
        }
        return record;
    }

    /// <summary>The request as it went out, secrets left out; an address that cannot be resolved is kept as typed.</summary>
    public static ResolvedRequest Describe(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment)
    {
        try
        {
            var snapshot = RequestSnapshot.Create(request, collection, environment, includeSecrets: false);
            var text = snapshot.HasTextBody ? snapshot.Text : snapshot.BodyMode is BodyMode.FormUrlEncoded or BodyMode.Multipart ? string.Join("\n", snapshot.Form.Select(row => row.Key + "=" + (PostmanScripts.LooksSecret(row.Key) ? Hidden : row.Value))) : snapshot.FilePath;
            return new ResolvedRequest
            {
                Method = snapshot.Method,
                Url = snapshot.Address.ToString(),
                Headers = snapshot.AllHeaders(basicAsHeader: false, withContentType: true).Select(header => new KeyValue(header.Key, header.Value)).ToList(),
                Body = text.Length > MaxBodyCharacters ? text[..MaxBodyCharacters] : text,
            };
        }
        catch (ApiRequestException)
        {
            return new ResolvedRequest { Method = request.Method, Url = request.Url };
        }
    }

    /// <summary>
    /// Adds a response at the top and drops the oldest ones beyond <paramref name="limit"/>; examples are never dropped
    /// and do not count towards it.
    /// </summary>
    public static void Add(ResponseHistoryFile file, ResponseRecord record, int limit = DefaultLimit)
    {
        file.Entries.Insert(0, record);
        Trim(file, limit);
    }

    public static void Trim(ResponseHistoryFile file, int limit = DefaultLimit)
    {
        var kept = 0;
        file.Entries.RemoveAll(entry => !entry.IsExample && ++kept > Math.Max(0, limit));
    }

    /// <summary>Saves an entry as an example. False when the request already has <see cref="MaxExamples"/> or the entry is gone.</summary>
    public static bool Pin(ResponseHistoryFile file, string entryId)
    {
        if (file.Entries.Find(entry => entry.Id == entryId) is not { } entry) return false;
        if (entry.IsExample) return true;
        if (file.Entries.Count(item => item.IsExample) >= MaxExamples) return false;
        entry.IsExample = true;
        return true;
    }

    /// <summary>Makes an example an ordinary entry again; it is then trimmed like the others.</summary>
    public static bool Unpin(ResponseHistoryFile file, string entryId, int limit = DefaultLimit)
    {
        if (file.Entries.Find(entry => entry.Id == entryId) is not { IsExample: true } entry) return false;
        entry.IsExample = false;
        Trim(file, limit);
        return true;
    }

    /// <summary>The newest example, which a new response is compared with.</summary>
    public static ResponseRecord? LatestExample(ResponseHistoryFile file) => file.Entries.Where(entry => entry.IsExample).MaxBy(entry => entry.ReceivedAt);

    // Cookies and anything named like a credential are history a person would not expect to find on disk.
    private static string MaskHeader(string name, string value)
    {
        if (name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
        {
            var equals = value.IndexOf('=', StringComparison.Ordinal);
            var end = value.IndexOf(';', StringComparison.Ordinal);
            return equals < 0 ? Hidden : value[..(equals + 1)] + Hidden + (end > equals ? value[end..] : "");
        }
        return name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
            || name.Contains("token", StringComparison.OrdinalIgnoreCase) || name.Contains("secret", StringComparison.OrdinalIgnoreCase) ? Hidden : value;
    }

    private static bool IsBinary(string? mediaType, byte[] body)
    {
        if (mediaType is { } type)
        {
            if (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || type.Contains("json", StringComparison.OrdinalIgnoreCase) || type.Contains("xml", StringComparison.OrdinalIgnoreCase)
                || type.Contains("javascript", StringComparison.OrdinalIgnoreCase) || type.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)) return false;
            if (type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || type.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) || type.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
                || type.Contains("octet-stream", StringComparison.OrdinalIgnoreCase) || type.Contains("zip", StringComparison.OrdinalIgnoreCase) || type.Contains("pdf", StringComparison.OrdinalIgnoreCase)) return true;
        }
        // No telling type: a zero byte in the first few kilobytes means it is not text.
        return body.AsSpan(0, Math.Min(body.Length, 4096)).IndexOf((byte)0) >= 0;
    }
}
