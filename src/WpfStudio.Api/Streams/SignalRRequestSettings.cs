using System.Text.Json;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Streams;

/// <summary>A hub method used from a request, with the arguments it was last invoked with.</summary>
public sealed class SignalRRememberedMethod
{
    public string Name { get; set; } = "";
    public string Arguments { get; set; } = "";
}

/// <summary>
/// What a request keeps of its SignalR hub: that it is one, whether negotiation is skipped, whether pings show, and the
/// methods used with their last arguments. It travels in the request's saved messages as one marked entry, so a
/// collection file keeps it without a new field on the request and an older build leaves it as it is.
/// </summary>
public sealed class SignalRRequestSettings
{
    /// <summary>The field of the saved message that carries these settings.</summary>
    public const string Marker = "signalR";
    public const int MaxMethods = 30;

    /// <summary>The request connects to a SignalR hub instead of sending.</summary>
    public bool IsHub { get; set; }
    public bool SkipNegotiation { get; set; }
    public bool ShowPings { get; set; }
    /// <summary>Newest first.</summary>
    public List<SignalRRememberedMethod> Methods { get; set; } = [];

    public bool IsEmpty => !IsHub && !SkipNegotiation && !ShowPings && Methods.Count == 0;

    /// <summary>The saved message that carries the settings.</summary>
    public SavedMessage ToSavedMessage() => new()
    {
        Name = "SignalR hub",
        Text = "",
        Extra = new Dictionary<string, JsonElement> { [Marker] = JsonSerializer.SerializeToElement(this, ApiJson.Options) },
    };

    /// <summary>The settings a saved message carries, or null when it is an ordinary WebSocket message.</summary>
    public static SignalRRequestSettings? From(SavedMessage message)
    {
        if (message.Extra?.TryGetValue(Marker, out var value) != true || value.ValueKind != JsonValueKind.Object) return null;
        try
        {
            return value.Deserialize<SignalRRequestSettings>(ApiJson.Options) ?? new SignalRRequestSettings();
        }
        catch (JsonException)
        {
            return new SignalRRequestSettings();
        }
    }

    /// <summary>Splits a request's saved messages into its WebSocket messages and its hub settings, if it has any.</summary>
    public static (List<SavedMessage> Messages, SignalRRequestSettings? Hub) Split(IEnumerable<SavedMessage>? messages)
    {
        var plain = new List<SavedMessage>();
        SignalRRequestSettings? hub = null;
        foreach (var message in messages ?? [])
        {
            if (From(message) is { } settings) hub ??= settings;
            else plain.Add(message);
        }
        return (plain, hub);
    }

    /// <summary>Remembers a method and its arguments, newest first, keeping at most <see cref="MaxMethods"/>.</summary>
    public static void Remember(List<SignalRRememberedMethod> methods, string name, string arguments)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        methods.RemoveAll(method => method.Name.Equals(name, StringComparison.Ordinal));
        methods.Insert(0, new SignalRRememberedMethod { Name = name, Arguments = arguments });
        if (methods.Count > MaxMethods) methods.RemoveRange(MaxMethods, methods.Count - MaxMethods);
    }
}
