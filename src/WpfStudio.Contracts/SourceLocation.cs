namespace WpfStudio.Contracts;

/// <summary><paramref name="LineText"/> is the source line the location is on, so a list of locations can show the code and not only where it is.</summary>
public sealed record SourceLocation(string Path, int Start, int Length, int Line, int Column, string? DisplayText = null,
    string? ExpectedTextHash = null, string? ProjectPath = null, string? ProjectName = null, string? LineText = null);

/// <summary>
/// A call hierarchy question: who calls the member at <paramref name="Position"/> of <paramref name="Path"/>, or what it calls.
/// <paramref name="SymbolId"/>, when given, names the member instead (a documentation comment id from an earlier answer), so a
/// caller found in a closed file can be asked about in turn.
/// </summary>
public sealed record CallHierarchyRequest(string Path, int Position, long Version, string? SymbolId = null);

/// <summary>
/// One call: where it is (<paramref name="Location"/>, its line of code), the member it is in or the member it calls
/// (<paramref name="Member"/>, as Type.Member), that member's id to ask about it in turn, and, for a call that reaches the
/// member through an interface or a base member, which one (<paramref name="Through"/>).
/// </summary>
public sealed record CallSite(SourceLocation Location, string Member, string? MemberId, string? Through = null);

/// <summary>The member asked about (as Type.Member), its id, and the calls found; <paramref name="Status"/> says why there are none when it is not obvious.</summary>
public sealed record CallHierarchyResult(string Member, string? MemberId, IReadOnlyList<CallSite> Calls, string? Status = null);
