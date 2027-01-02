namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// A kind of text, as Visual Studio names it.
/// </summary>
/// <param name="Name">The name, such as CSharp.</param>
/// <param name="Base">The kind that includes this one.</param>
/// <param name="Extensions">The files of this kind, each with its dot.</param>
internal sealed record ContentKind(string Name, string Base, params IReadOnlyList<string> Extensions);
