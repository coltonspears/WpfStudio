using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace.WpfRefactorings;

/// <summary>
/// "Convert 'Name' to an [ObservableProperty] field": in a partial class built on CommunityToolkit.Mvvm's ObservableObject (or
/// marked [ObservableObject] / [INotifyPropertyChanged]), a public auto-property becomes the field the toolkit's generator turns
/// back into the same property. Its documentation and initializer move to the field; its attributes target the generated property.
/// </summary>
internal sealed class WpfRefactoringObservableProperty : CodeRefactoringProvider
{
    private const string Namespace = "CommunityToolkit.Mvvm.ComponentModel";

    public override async Task ComputeRefactoringsAsync(CodeRefactoringContext context)
    {
        var (document, cancellationToken) = (context.Document, context.CancellationToken);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        // The generated property is public with a public setter; anything else would change the class's surface.
        if (root is null || WpfRefactoringSyntax.PropertyAt(root, context.Span) is not { Parent: ClassDeclarationSyntax type } property
            || !WpfRefactoringSyntax.IsPlainAutoProperty(property) || !type.Modifiers.Any(SyntaxKind.PartialKeyword)
            || property.Modifiers.Count(m => SyntaxFacts.IsAccessibilityModifier(m.Kind())) != 1 || !property.Modifiers.Any(SyntaxKind.PublicKeyword)
            || WpfRefactoringSyntax.Setter(property).Modifiers.Count > 0) return;
        var model = await WpfRefactoringCatalog.SemanticModelAsync(document, cancellationToken).ConfigureAwait(false);
        if (model?.Compilation.GetTypeByMetadataName(Namespace + ".ObservablePropertyAttribute") is null
            || model.GetDeclaredSymbol(property, cancellationToken) is not { Type.TypeKind: not TypeKind.Error } symbol) return;
        var owner = symbol.ContainingType;
        if (!WpfRefactoringSymbols.DerivesFrom(owner, Namespace + ".ObservableObject")
            && !owner.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is Namespace + ".ObservableObjectAttribute" or Namespace + ".INotifyPropertyChangedAttribute")) return;
        var field = WpfRefactoringSymbols.BackingFieldName(owner, symbol.Name);
        // The generator names the property after the field without its prefix, with a capital first letter: it must come back as this one.
        var bare = field.TrimStart('@');
        bare = bare.StartsWith("m_", StringComparison.Ordinal) ? bare[2..] : bare.TrimStart('_');
        if (bare.Length == 0 || char.ToUpperInvariant(bare[0]) + bare[1..] != symbol.Name || WpfRefactoringSymbols.HasMember(owner, field)) return;
        var title = $"Convert '{symbol.Name}' to an [ObservableProperty] field";
        context.RegisterRefactoring(CodeAction.Create(title, token => ConvertAsync(document, property, model, field, token), title));
    }

    private static async Task<Document> ConvertAsync(Document document, PropertyDeclarationSyntax property, SemanticModel model, string field, CancellationToken cancellationToken)
    {
        var tree = property.SyntaxTree;
        var (root, text) = (await tree.GetRootAsync(cancellationToken).ConfigureAwait(false), await tree.GetTextAsync(cancellationToken).ConfigureAwait(false));
        var type = (ClassDeclarationSyntax)property.Parent!;
        var layout = WpfRefactoringLayout.For(text, root, type);
        var (nl, indent) = (layout.NewLine, WpfRefactoringLayout.Indentation(text, property.GetFirstToken().SpanStart));
        // [X] on the property becomes [property: X]; [field: X] already meant the field.
        var attributes = string.Concat(property.AttributeLists.Select(list => indent + (list.Target?.Identifier.ValueText switch
        {
            null => "[property: " + string.Join(", ", list.Attributes.Select(a => a.WithoutTrivia().ToString())) + "]",
            "field" => "[" + string.Join(", ", list.Attributes.Select(a => a.WithoutTrivia().ToString())) + "]",
            _ => list.WithoutTrivia().ToString(),
        }) + nl));
        var typeText = property.Type.WithoutTrivia().ToString();
        var parsed = WpfRefactoringSyntax.Member($"[ObservableProperty]{nl}{attributes}{indent}private {typeText} {field}{WpfRefactoringSyntax.Initializer(property)};", tree);
        // The documentation and comments above the property move to the field, and so does whatever followed it on its line.
        var trailing = property.Initializer is null ? property.AccessorList!.CloseBraceToken.TrailingTrivia : property.SemicolonToken.TrailingTrivia;
        var replacement = parsed.WithLeadingTrivia(property.GetLeadingTrivia()).WithTrailingTrivia(trailing);
        var changedRoot = root.ReplaceNode(property, replacement);
        changedRoot = WpfRefactoringSyntax.AddUsings(changedRoot, WpfRefactoringSymbols.MissingNamespaces(model, property.SpanStart, (Namespace, "ObservablePropertyAttribute")), layout);
        return await WpfRefactoringSyntax.FinishAsync(document, changedRoot, layout, cancellationToken).ConfigureAwait(false);
    }
}
