using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace.WpfRefactorings;

/// <summary>
/// "Convert 'Name' to a dependency property": an auto-property of a <c>DependencyObject</c> becomes a registered dependency
/// property and its CLR wrapper. A property with a non-public setter becomes a read-only one registered through a key.
/// </summary>
internal sealed class WpfRefactoringDependencyProperty : CodeRefactoringProvider
{
    public const string DependencyObject = "System.Windows.DependencyObject";

    public override async Task ComputeRefactoringsAsync(CodeRefactoringContext context)
    {
        var (document, cancellationToken) = (context.Document, context.CancellationToken);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || WpfRefactoringSyntax.PropertyAt(root, context.Span) is not { } property || !WpfRefactoringSyntax.IsPlainAutoProperty(property)) return;
        var model = await WpfRefactoringCatalog.SemanticModelAsync(document, cancellationToken).ConfigureAwait(false);
        if (model?.GetDeclaredSymbol(property, cancellationToken) is not { } symbol || symbol.Type.TypeKind == TypeKind.Error
            || !WpfRefactoringSymbols.DerivesFrom(symbol.ContainingType, DependencyObject)) return;
        var (name, owner) = (symbol.Name, symbol.ContainingType);
        var readOnly = WpfRefactoringSyntax.Setter(property).Modifiers.Count > 0;
        if (WpfRefactoringSymbols.HasMember(owner, name + "Property") || (readOnly && WpfRefactoringSymbols.HasMember(owner, name + "PropertyKey"))) return;
        if (!TryDefaultValue(model, property, symbol, cancellationToken, out var defaultValue)) return;
        var title = $"Convert '{name}' to a {(readOnly ? "read-only " : "")}dependency property";
        context.RegisterRefactoring(CodeAction.Create(title, token => ConvertAsync(document, property, symbol, model, defaultValue, false, token), title));
        if (!WpfRefactoringSymbols.HasMember(owner, $"On{name}Changed"))
            context.RegisterRefactoring(CodeAction.Create(title + " with a change callback",
                token => ConvertAsync(document, property, symbol, model, defaultValue, true, token), title + " with a change callback"));
    }

    /// <summary>
    /// The default value for the metadata, or null for none. Only an initializer that is a constant, <c>null</c>, <c>default</c> or
    /// an enum member can be one: anything else would be evaluated once and shared by every instance, so the action is not offered.
    /// </summary>
    internal static bool TryDefaultValue(SemanticModel model, PropertyDeclarationSyntax property, IPropertySymbol symbol, CancellationToken cancellationToken, out string? value)
    {
        var type = symbol.Type;
        var typeText = property.Type.WithoutTrivia().ToString();
        var nullableValue = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        // A value type's dependency property defaults to null unless told otherwise, which its wrapper's cast cannot unbox.
        var fallback = (type.IsValueType && !nullableValue) || type is ITypeParameterSymbol { IsReferenceType: false } ? $"default({typeText})" : null;
        value = null;
        switch (property.Initializer?.Value)
        {
            case null:
            case LiteralExpressionSyntax literal when literal.Kind() is SyntaxKind.DefaultLiteralExpression or SyntaxKind.NullLiteralExpression:
                value = fallback;
                return true;
            case DefaultExpressionSyntax explicitDefault:
                value = explicitDefault.WithoutTrivia().ToString();
                return true;
            case { } initializer when model.GetConstantValue(initializer, cancellationToken).HasValue:
                var text = initializer.WithoutTrivia().ToString();
                var target = nullableValue ? ((INamedTypeSymbol)type).TypeArguments[0] : type;
                var actual = model.GetTypeInfo(initializer, cancellationToken).Type;
                // PropertyMetadata takes object: 0 for a double property would box an int, and registration would throw.
                value = target.IsValueType && actual is not null && !SymbolEqualityComparer.Default.Equals(actual, target)
                    ? $"({typeText}){(initializer is LiteralExpressionSyntax or IdentifierNameSyntax or MemberAccessExpressionSyntax ? text : $"({text})")}"
                    : text;
                return true;
            default:
                return false;
        }
    }

    private static async Task<Document> ConvertAsync(Document document, PropertyDeclarationSyntax property, IPropertySymbol symbol, SemanticModel model,
        string? defaultValue, bool callback, CancellationToken cancellationToken)
    {
        var tree = property.SyntaxTree;
        var (root, text) = (await tree.GetRootAsync(cancellationToken).ConfigureAwait(false), await tree.GetTextAsync(cancellationToken).ConfigureAwait(false));
        var type = (ClassDeclarationSyntax)property.Parent!;
        var layout = WpfRefactoringLayout.For(text, root, type);
        var (nl, indent, name, position) = (layout.NewLine, WpfRefactoringLayout.Indentation(text, property.GetFirstToken().SpanStart), symbol.Name, property.SpanStart);
        var typeOf = symbol.Type.ToMinimalDisplayString(model, position, WpfRefactoringSymbols.TypeFormat);
        var owner = symbol.ContainingType.ToMinimalDisplayString(model, position, WpfRefactoringSymbols.TypeFormat);
        var setter = WpfRefactoringSyntax.Setter(property);
        var readOnly = setter.Modifiers.Count > 0;
        var changed = $"On{name}Changed";
        var arguments = string.Join(", ", new[] { defaultValue, callback ? changed : null }.OfType<string>());
        var metadata = arguments.Length > 0 ? $", new PropertyMetadata({arguments})" : readOnly ? ", new PropertyMetadata()" : "";
        var access = WpfRefactoringSyntax.Accessibility(property.Modifiers);
        var registration = $"(nameof({name}), typeof({typeOf}), typeof({owner}){metadata});{nl}";
        string[] fields = readOnly
            ? [$"{indent}{WpfRefactoringSyntax.Accessibility(setter.Modifiers)}static readonly DependencyPropertyKey {name}PropertyKey = DependencyProperty.RegisterReadOnly{registration}",
               $"{indent}{access}static readonly DependencyProperty {name}Property = {name}PropertyKey.DependencyProperty;{nl}"]
            : [$"{indent}{access}static readonly DependencyProperty {name}Property = DependencyProperty.Register{registration}"];
        var (separation, rest) = WpfRefactoringSyntax.SplitLeading(property.GetLeadingTrivia());
        var added = fields.Select(field => WpfRefactoringSyntax.Member(field, tree)).ToList();
        added[0] = added[0].WithLeadingTrivia(separation.AddRange(added[0].GetLeadingTrivia()));
        var cast = property.Type.WithoutTrivia().ToString();
        added.Add(WpfRefactoringSyntax.WithExpressionAccessors(property, $"({cast})GetValue({name}Property)", $"SetValue({name}{(readOnly ? "PropertyKey" : "Property")}, value)")
            .WithLeadingTrivia(rest));
        if (callback)
            added.Add(WpfRefactoringSyntax.Member($"{nl}{indent}private static void {changed}(DependencyObject d, DependencyPropertyChangedEventArgs e){nl}{indent}{{{nl}"
                + $"{indent}{layout.Unit}var self = ({owner})d;{nl}{indent}}}{nl}", tree));
        var index = type.Members.IndexOf(property);
        var changedRoot = root.ReplaceNode(type, type.WithMembers(type.Members.RemoveAt(index).InsertRange(index, added)));
        changedRoot = WpfRefactoringSyntax.AddUsings(changedRoot, WpfRefactoringSymbols.MissingNamespaces(model, position, ("System.Windows", "DependencyProperty")), layout);
        return await WpfRefactoringSyntax.FinishAsync(document, changedRoot, layout, cancellationToken).ConfigureAwait(false);
    }
}
