using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// A type a C# file declares, as the navigation bar lists it. <paramref name="Depth"/> is how deeply it is nested in other types,
/// and <paramref name="FullName"/> names it with those types, as the members of its file name their container. <paramref name="Namespace"/>
/// tells apart types of one name in different namespaces of the file.
/// </summary>
public sealed record NavigationType(string Name, string Kind, string FullName, int Depth, int Start, int End, int Line, int Column, string? Namespace = null)
{
    /// <summary>Stands for a program's top-level statements, whose members are the local functions among them.</summary>
    public bool IsTopLevel => Kind == NavigationBar.TopLevelKind;
}

/// <summary>
/// A member of a type. <paramref name="Path"/> is set for one declared in another file, another part of a partial type or a base type,
/// and <paramref name="Origin"/> then says where; offsets and lines are then those of that file.
/// </summary>
public sealed record NavigationMember(string Name, string Kind, string? Type, int Start, int End, int Line, int Column, string? Path = null, string? Origin = null)
{
    public bool IsElsewhere => Path is not null;
}

/// <summary>
/// What the navigation bar above a C# editor shows: the types the file declares and the members of the one the caret is in, made
/// from the file's outline, which its syntax alone gives.
/// </summary>
public static class NavigationBar
{
    public const string TopLevelKind = SyntaxOutline.TopLevelKind;
    private static readonly HashSet<string> TypeKinds = ["Class", "Record", "Interface", "Struct", "Enum", "Delegate", TopLevelKind];

    public static bool IsTypeKind(string kind) => TypeKinds.Contains(kind);

    /// <summary>The type at a place in a file and its member there, from the text alone. Null for a file without types.</summary>
    public static (NavigationType Type, NavigationMember? Member)? Read(string text, int caret, CancellationToken cancellationToken)
    {
        var outline = SyntaxOutline.Declarations(CSharpSyntaxTree.ParseText(text, cancellationToken: cancellationToken).GetRoot(cancellationToken), cancellationToken);
        return TypeAt(Types(outline), caret) is { } type ? (type, MemberAt(Members(outline, type), caret)) : null;
    }

    /// <summary>The file's types in the order they are written, so that nested ones follow the type they are in.</summary>
    public static IReadOnlyList<NavigationType> Types(IReadOnlyList<OutlineEntry> outline)
    {
        var types = new List<NavigationType>();
        foreach (var entry in outline)
        {
            if (!IsTypeKind(entry.Kind)) continue;
            var simple = SimpleName(entry.Name);
            types.Add(new(entry.Name, entry.Kind, entry.Kind == TopLevelKind ? "" : entry.Container is null ? simple : entry.Container + "." + simple,
                entry.Container is null ? 0 : entry.Container.Count(c => c == '.') + 1, entry.Start, entry.End, entry.Line, entry.Column, entry.Namespace));
        }
        return types;
    }

    /// <summary>
    /// The innermost type the caret is in. Outside every type, as in the usings, the next type below the caret, or the last one: the bar
    /// still offers the members of the type one is about to read. Null only for a file without types.
    /// </summary>
    public static NavigationType? TypeAt(IReadOnlyList<NavigationType> types, int caret)
    {
        NavigationType? inside = null;
        foreach (var type in types)
            if (type.Start <= caret && caret <= type.End && (inside is null || type.Start >= inside.Start)) inside = type;
        return inside ?? types.FirstOrDefault(type => type.Start > caret) ?? types.LastOrDefault();
    }

    /// <summary>The members the file declares in <paramref name="type"/>, by position or by name. Nested types are not members: the type list has them.</summary>
    public static IReadOnlyList<NavigationMember> Members(IReadOnlyList<OutlineEntry> outline, NavigationType? type, bool byName = false)
    {
        if (type is null || type.Kind is "Delegate") return [];
        string? owner = type.IsTopLevel ? null : type.FullName;
        var members = outline.Where(entry => !IsTypeKind(entry.Kind) && entry.Container == owner && (type.IsTopLevel || entry.Namespace == type.Namespace))
            .Select(entry => new NavigationMember(entry.Name, entry.Kind, entry.Type, entry.Start, entry.End, entry.Line, entry.Column));
        return Order(members, byName);
    }

    /// <summary>By position, as written; or by name, those of a name by position.</summary>
    public static IReadOnlyList<NavigationMember> Order(IEnumerable<NavigationMember> members, bool byName) => byName
        ? members.OrderBy(member => SimpleName(member.Name), StringComparer.OrdinalIgnoreCase).ThenBy(member => member.Path, StringComparer.OrdinalIgnoreCase).ThenBy(member => member.Start).ToArray()
        : members.OrderBy(member => member.Path is null ? 0 : 1).ThenBy(member => member.Path, StringComparer.OrdinalIgnoreCase).ThenBy(member => member.Start).ToArray();

    /// <summary>The member of this file the caret is in; null between members. Of several declared together, as <c>int a, b;</c>, the first.</summary>
    public static NavigationMember? MemberAt(IReadOnlyList<NavigationMember> members, int caret)
    {
        NavigationMember? found = null;
        foreach (var member in members)
            if (!member.IsElsewhere && member.Start <= caret && caret <= member.End && (found is null || member.Start > found.Start)) found = member;
        return found;
    }

    /// <summary>A declaration's name without its type parameters or parameters: <c>Cart</c> for <c>Cart&lt;T&gt;</c>, <c>Save</c> for <c>Save(int count)</c>.</summary>
    public static string SimpleName(string name)
    {
        int end = name.IndexOfAny(['<', '(', '[']);
        return end > 0 ? name[..end] : name;
    }
}
