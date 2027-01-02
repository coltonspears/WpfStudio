namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Something an extension uses that doesn't fully work.
/// </summary>
/// <param name="Use">What it uses.</param>
/// <param name="Support">How well it is supported.</param>
/// <param name="Note">What is missing, in words for the user.</param>
/// <param name="UsedBy">The names of the assemblies that use it.</param>
/// <param name="IsInOwnCode">Whether the extension's own assemblies use it, and not only a library that it brings.</param>
public sealed record ApiFinding(ApiUse Use, ApiSupport Support, string Note, IReadOnlyList<string> UsedBy, bool IsInOwnCode);
