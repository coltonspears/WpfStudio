using WpfStudio.Api.Models;

namespace WpfStudio.Api.Requests;

/// <summary>What text with <c>{{variables}}</c> turns into, shown before sending so a wrong environment is noticed.</summary>
public sealed record VariablePreviewResult(string Text, IReadOnlyList<string> Missing);

public static class VariablePreview
{
    public const string Mask = "••••••";
    private const int MaxCharacters = 400;

    /// <summary>
    /// The text with every known variable filled in, secrets shown as <see cref="Mask"/>, and the names nothing defines;
    /// null when the text uses no variables. Generated values such as <c>{{$guid}}</c> stay as typed: each send makes a new one.
    /// </summary>
    public static VariablePreviewResult? For(string? text, ApiCollection? collection, ApiEnvironment? environment)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("{{", StringComparison.Ordinal)) return null;
        static IEnumerable<KeyValue> Masked(IEnumerable<KeyValue>? variables) =>
            (variables ?? []).Select(variable => variable.Secret ? new KeyValue { Key = variable.Key, Value = Mask, Enabled = variable.Enabled } : variable);
        var resolver = new VariableResolver(Masked(collection?.Variables), Masked(environment?.Variables));
        // A dynamic name is kept by escaping it out of the resolver's reach and back.
        const string Open = "\u0001";
        var shielded = text.Replace("{{$", Open, StringComparison.Ordinal);
        var resolved = resolver.Resolve(shielded).Replace(Open, "{{$", StringComparison.Ordinal);
        if (resolved.Length > MaxCharacters) resolved = resolved[..MaxCharacters] + "…";
        return new VariablePreviewResult(resolved, resolver.Unresolved(text));
    }
}
