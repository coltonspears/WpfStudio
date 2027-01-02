namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// A file inside an assembly.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="Content">What it holds.</param>
public sealed record EmbeddedResource(string Name, byte[] Content);
