namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A value in a registration file.
/// </summary>
/// <param name="Name">Its name. Empty for the section's default value.</param>
/// <param name="Text">What it holds, when it is text.</param>
/// <param name="Number">What it holds, when it is a number.</param>
/// <param name="Bytes">What it holds, when it is binary.</param>
public sealed record PkgdefValue(string Name, string? Text, long? Number, byte[]? Bytes);
