namespace WpfStudio.Contracts;

/// <summary>
/// A type hierarchy or go-to-base question about the symbol at <paramref name="Position"/> of <paramref name="Path"/>. A XAML file
/// sends its buffer as <paramref name="Text"/> (and the project it is read in, when it belongs to several), since the language
/// worker does not hold XAML text. <paramref name="TypeId"/>, when given, names the type instead (a documentation comment id from
/// an earlier answer), so a row of a hierarchy can become the start of a new one.
/// </summary>
public sealed record TypeHierarchyRequest(string Path, int Position, long Version, string? Text = null, string? ProjectPath = null, string? TypeId = null);

/// <summary>Where a type stands relative to the type asked about.</summary>
public enum TypeHierarchyRelation { Self, Base, Interface, Derived }

/// <summary>
/// One type of a hierarchy, in the order a tree shows it: <paramref name="Depth"/> is how far it is indented and
/// <paramref name="Parent"/> the index of the row it hangs under (-1 for a top row). <paramref name="Location"/> is its declaration,
/// null when it is declared in an assembly (<paramref name="Assembly"/>). <paramref name="Members"/> are the members of the type asked
/// about that override or implement a member declared in this type, or, for a derived type, its members that override the asked
/// type's members.
/// </summary>
public sealed record TypeHierarchyNode(string Name, string? TypeId, string Kind, TypeHierarchyRelation Relation, int Depth, int Parent,
    SourceLocation? Location, string? Assembly, IReadOnlyList<string> Members);

/// <summary>
/// The hierarchy of <paramref name="Type"/>: base types from <c>object</c> down, the type itself, the types derived from it (or that
/// implement it) in the solution, then the interfaces it implements. <paramref name="Truncated"/> says the derived types were cut at
/// a bound; <paramref name="Status"/> says why there is nothing when it is not obvious.
/// </summary>
public sealed record TypeHierarchyResult(string Type, string? TypeId, IReadOnlyList<TypeHierarchyNode> Nodes, bool Truncated = false, string? Status = null);

/// <summary>A member or type that the symbol asked about overrides, implements or derives from; <paramref name="Location"/> is null for one declared in an assembly.</summary>
public sealed record BaseTarget(string Name, SourceLocation? Location, string? Assembly);

/// <summary>What the symbol at a position (<paramref name="Symbol"/>) overrides, implements or derives from, nearest first; <paramref name="Status"/> says why there is nothing.</summary>
public sealed record BaseTargetsResult(string Symbol, IReadOnlyList<BaseTarget> Targets, string? Status = null);
