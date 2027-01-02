namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// A class or member that an assembly exports for Visual Studio to find, such as a tagger for C# files.
/// </summary>
/// <param name="Type">The full name of the class.</param>
/// <param name="Member">The exported field or property. Empty when the class itself is exported.</param>
/// <param name="Contracts">What it is exported as.</param>
/// <param name="ContentTypes">The kinds of files it is for, such as <c>CSharp</c>.</param>
/// <param name="Roles">The roles a view must have for it, such as <c>DOCUMENT</c>.</param>
public sealed record ExportedPart(
    string Type,
    string Member,
    IReadOnlyList<string> Contracts,
    IReadOnlyList<string> ContentTypes,
    IReadOnlyList<string> Roles)
{
    /// <summary>
    /// The path of the library in the package.
    /// </summary>
    public string Library { get; init; } = "";
}
