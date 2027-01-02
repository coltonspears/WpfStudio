namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// A kind of word that extensions can use without defining it.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Base">The kind that includes it.</param>
/// <param name="Color">The theme's name for its colour, if it has one of its own.</param>
internal sealed record StandardClassification(string Name, string Base, string? Color = null);
