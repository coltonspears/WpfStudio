using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace;

/// <summary>
/// The members of a type that its own file does not show: those of its other partial parts, and those it inherits from base types
/// declared in the solution. The navigation bar lists them after the file's own, so that a member of a view model split over
/// several files, or of its base class, is one click away.
/// </summary>
public static class TypeMembers
{
    public const int Limit = 300;

    private static readonly SymbolDisplayFormat Signature = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeParamsRefOut,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    /// <summary>A member found elsewhere. <paramref name="Origin"/> is the other file's name, or the base type's.</summary>
    public sealed record Found(ISymbol Symbol, Location Location, string Name, string Kind, string? Type, string Origin, bool Inherited);

    /// <summary>The members of the innermost type declared around <paramref name="position"/> in <paramref name="document"/>; empty outside a type.</summary>
    public static async Task<IReadOnlyList<Found>> FindAsync(Document document, int position, CancellationToken cancellationToken)
    {
        if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root || root.FullSpan.IsEmpty) return [];
        var token = root.FindToken(Math.Clamp(position, 0, root.FullSpan.End - 1));
        if (token.Parent?.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault() is not { } declaration) return [];
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (model?.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type) return [];
        var tree = declaration.SyntaxTree;
        var solution = document.Project.Solution;
        bool Authored(Location location) => location.IsInSource && ToolkitMembers.IsAuthored(location)
            && solution.GetDocument(location.SourceTree) is not (null or SourceGeneratedDocument);

        var found = new List<Found>();
        // The names this file or a nearer type already offers: an override is listed where it is, not with what it overrides.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in type.GetMembers())
        {
            if (!Listed(member)) continue;
            if (member.Locations.Any(location => location.SourceTree == tree))
            {
                seen.Add(member.Name);
                continue;
            }
            if (member.Locations.FirstOrDefault(Authored) is not { } location) continue;
            seen.Add(member.Name);
            found.Add(Describe(member, location, System.IO.Path.GetFileName(location.SourceTree!.FilePath), inherited: false));
        }
        for (var baseType = type.BaseType; baseType is not null && baseType.SpecialType == SpecialType.None && found.Count < Limit; baseType = baseType.BaseType)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var added = new List<string>();
            foreach (var member in baseType.GetMembers())
            {
                if (!Listed(member) || member.DeclaredAccessibility == Accessibility.Private || member is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor }
                    || seen.Contains(member.Name) || member.Locations.FirstOrDefault(Authored) is not { } location) continue;
                added.Add(member.Name);
                found.Add(Describe(member, location, baseType.Name, inherited: true));
            }
            seen.UnionWith(added);
        }
        return found.Take(Limit).ToArray();
    }

    // What a reader of the type would call its members: not accessors, backing fields or nested types, which the type list shows.
    private static bool Listed(ISymbol member) => !member.IsImplicitlyDeclared && member switch
    {
        IMethodSymbol method => method.MethodKind is MethodKind.Ordinary or MethodKind.Constructor or MethodKind.UserDefinedOperator or MethodKind.Conversion or MethodKind.Destructor,
        IPropertySymbol or IFieldSymbol or IEventSymbol => true,
        _ => false
    };

    private static Found Describe(ISymbol member, Location location, string origin, bool inherited)
    {
        ITypeSymbol? type = member switch
        {
            IMethodSymbol { MethodKind: not MethodKind.Constructor } method => method.ReturnType,
            IPropertySymbol property => property.Type,
            IFieldSymbol { ContainingType.TypeKind: not TypeKind.Enum } field => field.Type,
            IEventSymbol @event => @event.Type,
            _ => null
        };
        var name = member is IPropertySymbol { IsIndexer: true } indexer
            ? "this[" + string.Join(", ", indexer.Parameters.Select(parameter => parameter.ToDisplayString(Signature))) + "]"
            : member.ToDisplayString(Signature);
        return new(member, location, name, SymbolNavigation.KindOf(member), type?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), origin, inherited);
    }
}
