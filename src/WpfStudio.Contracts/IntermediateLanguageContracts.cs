namespace WpfStudio.Contracts;

/// <summary>The member or type at <paramref name="Position"/> of <paramref name="Path"/>, a C# document of the workspace or a decompiled file.</summary>
public sealed record IntermediateLanguageRequest(string Path, int Position, long Version);

/// <summary>
/// The read-only file with the instructions the compiler makes of it. Without a <paramref name="Path"/>, <paramref name="Status"/>
/// says why there is none.
/// </summary>
public sealed record IntermediateLanguageResult(string? Path, string Status);
