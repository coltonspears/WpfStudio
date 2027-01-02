namespace WpfStudio.Extensibility.Languages.Signatures;

/// <summary>
/// A way to write a call.
/// </summary>
/// <param name="Text">All of it, such as <c>Add(int a, int b)</c>.</param>
/// <param name="Description">What it does. Null for nothing.</param>
/// <param name="Parameters">What goes between the brackets.</param>
public sealed record CallSignature(string Text, string? Description, IReadOnlyList<CallParameter> Parameters);
