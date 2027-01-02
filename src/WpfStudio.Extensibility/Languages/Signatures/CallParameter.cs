namespace WpfStudio.Extensibility.Languages.Signatures;

/// <summary>
/// A parameter of a call.
/// </summary>
/// <param name="Text">How the call writes it, such as <c>int a</c>.</param>
/// <param name="Description">What it is for. Null for nothing.</param>
public sealed record CallParameter(string Text, string? Description);
