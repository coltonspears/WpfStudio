namespace WpfStudio.Contracts;

/// <summary>
/// The decompiled source of the type or member at <paramref name="Position"/> of <paramref name="Path"/>, a C# document of the
/// workspace or a decompiled file itself. With <paramref name="Decompile"/> false the worker answers only what it has without
/// decompiling: a file already cached, or source somewhere in the solution; otherwise it says what it would decompile.
/// </summary>
public sealed record DecompiledSourceRequest(string Path, int Position, long Version, bool Decompile = true)
{
    /// <summary>Asks for the type of what is at the position, as of a variable, and not for the thing itself.</summary>
    public bool OfType { get; init; }
}

/// <summary>
/// Where to go: a declaration in a decompiled, read-only file, or in source when the symbol has some. With no locations,
/// <paramref name="Status"/> says why. <paramref name="Pending"/> is set when the request did not allow decompiling and
/// <paramref name="TypeName"/> (such as <c>System.Linq.Enumerable</c>) still has to be decompiled.
/// </summary>
public sealed record DecompiledSourceResult(IReadOnlyList<SourceLocation> Locations, string? Status = null, string? TypeName = null, bool Pending = false);
