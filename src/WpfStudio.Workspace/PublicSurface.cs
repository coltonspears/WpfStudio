using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// The declarations of a project that other projects can use: public and protected ones, and internal ones when the assembly makes
/// its internals visible to another. An edit that renames, removes or changes one of them can break a project that uses it.
/// </summary>
public static class PublicSurface
{
    // Everything a use from another project depends on: name, containing type and namespace, accessibility, modifiers, kind,
    // type, parameters with their names (named arguments use them) and the accessors of a property.
    private static readonly SymbolDisplayFormat Signature = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints | SymbolDisplayGenericsOptions.IncludeVariance,
        memberOptions: SymbolDisplayMemberOptions.IncludeAccessibility | SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeModifiers
            | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeExplicitInterface | SymbolDisplayMemberOptions.IncludeRef,
        kindOptions: SymbolDisplayKindOptions.IncludeMemberKeyword | SymbolDisplayKindOptions.IncludeTypeKeyword,
        parameterOptions: SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut
            | SymbolDisplayParameterOptions.IncludeExtensionThis,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>
    /// The declarations other projects can use that <paramref name="after"/> no longer has as <paramref name="before"/> had them, in the
    /// files the edit changes, by project. A declaration only added breaks nothing and is not listed. A project without a file path is named by its name.
    /// </summary>
    public static async Task<IReadOnlyList<ApiChange>> ChangedAsync(Solution before, Solution after, CancellationToken cancellationToken)
    {
        var changes = new List<ApiChange>();
        foreach (var project in after.GetChanges(before).GetProjectChanges())
        {
            var old = new Dictionary<string, string>(StringComparer.Ordinal);
            var now = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var id in project.GetChangedDocuments(onlyGetDocumentsWithTextChanges: true))
            {
                await CollectAsync(before.GetDocument(id), old, cancellationToken).ConfigureAwait(false);
                await CollectAsync(after.GetDocument(id), now, cancellationToken).ConfigureAwait(false);
            }
            foreach (var id in project.GetRemovedDocuments()) await CollectAsync(before.GetDocument(id), old, cancellationToken).ConfigureAwait(false);
            // A declaration moved to a new file is not gone.
            foreach (var id in project.GetAddedDocuments()) await CollectAsync(after.GetDocument(id), now, cancellationToken).ConfigureAwait(false);
            var gone = old.Where(pair => !now.ContainsKey(pair.Key)).Select(pair => pair.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (gone.Length > 0) changes.Add(new(project.OldProject.FilePath ?? project.OldProject.Name, gone));
        }
        return changes;
    }

    private static async Task CollectAsync(Document? document, Dictionary<string, string> declarations, CancellationToken cancellationToken)
    {
        if (document is null || await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root
            || await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) return;
        var internalsVisible = model.Compilation.Assembly.GetAttributes().Any(attribute => attribute.AttributeClass?.Name == "InternalsVisibleToAttribute");
        // Bodies and initializers declare nothing another project sees.
        foreach (var node in root.DescendantNodes(node => node is not (BlockSyntax or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax)))
        {
            if (node is ParameterSyntax or TypeParameterSyntax) continue;
            var symbol = model.GetDeclaredSymbol(node, cancellationToken);
            if (symbol is not (INamedTypeSymbol or IMethodSymbol { MethodKind: not (MethodKind.LocalFunction or MethodKind.AnonymousFunction) } or IPropertySymbol or IFieldSymbol or IEventSymbol)
                || !Visible(symbol, internalsVisible)) continue;
            declarations.TryAdd(symbol.ToDisplayString(Signature), symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat));
            // What a type has without a declaration of its own: its default constructor, and a record's constructor and properties from its parameters.
            if (symbol is INamedTypeSymbol type)
                foreach (var member in type.GetMembers().Where(member => (member is IMethodSymbol { MethodKind: MethodKind.Constructor }
                    || member is IPropertySymbol && member.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax(cancellationToken) is ParameterSyntax)) && Visible(member, internalsVisible)))
                    declarations.TryAdd(member.ToDisplayString(Signature), member.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat));
        }
    }

    /// <summary>Whether code in another assembly can use <paramref name="symbol"/>: no private container, and no internal one unless internals are made visible.</summary>
    private static bool Visible(ISymbol symbol, bool internalsVisible)
    {
        for (var current = symbol; current is not null and not INamespaceSymbol; current = current.ContainingSymbol)
            switch (current.DeclaredAccessibility)
            {
                case Accessibility.Private:
                    return false;
                case Accessibility.Internal or Accessibility.ProtectedAndInternal when !internalsVisible:
                    return false;
            }
        return true;
    }
}
