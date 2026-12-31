namespace WpfStudio.App.Features.Api;

/// <summary>
/// What <see cref="JsonIndenter"/> made of a text: the indented JSON, or the text as it was and why it is not JSON.
/// </summary>
internal sealed record JsonIndentResult(string Text, string? Problem = null);
