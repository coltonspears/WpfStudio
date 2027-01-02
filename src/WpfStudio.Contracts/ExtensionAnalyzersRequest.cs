namespace WpfStudio.Contracts;

/// <summary>
/// Gives every C# project the analyzers, fixes and refactorings of extensions.
/// </summary>
/// <param name="Paths">The libraries, all of them: those of an earlier request that aren't named here are taken out again.</param>
public sealed record ExtensionAnalyzersRequest(IReadOnlyList<string> Paths);
