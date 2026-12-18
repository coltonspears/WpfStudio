using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace.WpfRefactorings;

/// <summary>
/// On a dependency property field: "Add property 'Name' for 'NameProperty'" when a <c>Register</c>ed property has no CLR
/// wrapper, and "Add GetName and SetName for attached property 'Name'" when a <c>RegisterAttached</c> one lacks its accessors.
/// The name and type are read from the registration call.
/// </summary>
internal sealed class WpfRefactoringWrapper : CodeRefactoringProvider
{
    public override async Task ComputeRefactoringsAsync(CodeRefactoringContext context)
    {
        var (document, cancellationToken) = (context.Document, context.CancellationToken);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || WpfRefactoringSyntax.FieldAt(root, context.Span) is not { Parent: ClassDeclarationSyntax, Declaration.Variables: [var variable] } field
            || !field.Modifiers.Any(SyntaxKind.StaticKeyword)
            || variable.Initializer?.Value is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Register" or "RegisterAttached" } access } call
            || call.ArgumentList.Arguments.Count < 3 || call.ArgumentList.Arguments[1].Expression is not TypeOfExpressionSyntax typeOf
            || NameOf(call.ArgumentList.Arguments[0].Expression) is not { } name) return;
        var attached = access.Name.Identifier.ValueText == "RegisterAttached";
        var model = await WpfRefactoringCatalog.SemanticModelAsync(document, cancellationToken).ConfigureAwait(false);
        if (model?.GetSymbolInfo(call, cancellationToken).Symbol is not IMethodSymbol { ContainingType: var registrar } || registrar.ToDisplayString() != "System.Windows.DependencyProperty"
            || model.GetDeclaredSymbol(variable, cancellationToken) is not IFieldSymbol { ContainingType: var owner } symbol
            || model.GetTypeInfo(typeOf.Type, cancellationToken).Type is not { TypeKind: not TypeKind.Error }) return;
        if (!attached)
        {
            // The wrapper belongs in the class the property is registered for, which must be the one declaring the field.
            if (owner.IsStatic || !WpfRefactoringSymbols.DerivesFrom(owner, WpfRefactoringDependencyProperty.DependencyObject) || WpfRefactoringSymbols.HasMember(owner, name)
                || call.ArgumentList.Arguments[2].Expression is not TypeOfExpressionSyntax ownerOf
                || !SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(ownerOf.Type, cancellationToken).Type?.OriginalDefinition, owner.OriginalDefinition)) return;
            var title = $"Add property '{name}' for '{symbol.Name}'";
            context.RegisterRefactoring(CodeAction.Create(title, token => AddAsync(document, field, model, name, typeOf, null, token), title));
            return;
        }
        var (get, set) = (!owner.GetMembers("Get" + name).IsEmpty, !owner.GetMembers("Set" + name).IsEmpty);
        if (get && set) return;
        var methods = get ? $"Set{name}" : set ? $"Get{name}" : $"Get{name} and Set{name}";
        var attachedTitle = $"Add {methods} for attached property '{name}'";
        context.RegisterRefactoring(CodeAction.Create(attachedTitle, token => AddAsync(document, field, model, name, typeOf, (!get, !set), token), attachedTitle));
    }

    // nameof(Name) or "Name".
    private static string? NameOf(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) && SyntaxFacts.IsValidIdentifier(literal.Token.ValueText) => literal.Token.ValueText,
        InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" }, ArgumentList.Arguments: [var argument] } => argument.Expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            _ => null,
        },
        _ => null,
    };

    /// <summary>
    /// The element type the owner's other attached-property accessors take (<c>GetX(UIElement element)</c>), so new ones match;
    /// <c>DependencyObject</c> when it has none.
    /// </summary>
    private static string ElementType(INamedTypeSymbol owner, SemanticModel model, int position) =>
        owner.GetMembers().OfType<IMethodSymbol>().Where(m => m is { IsStatic: true, Parameters.Length: 1 } && m.Name.StartsWith("Get", StringComparison.Ordinal)
                && WpfRefactoringSymbols.DerivesFrom(m.Parameters[0].Type, WpfRefactoringDependencyProperty.DependencyObject))
            .Select(m => m.Parameters[0].Type.ToMinimalDisplayString(model, position, WpfRefactoringSymbols.TypeFormat)).FirstOrDefault() ?? "DependencyObject";

    private static async Task<Document> AddAsync(Document document, FieldDeclarationSyntax field, SemanticModel model, string name, TypeOfExpressionSyntax typeOf,
        (bool Get, bool Set)? attached, CancellationToken cancellationToken)
    {
        var tree = field.SyntaxTree;
        var (root, text) = (await tree.GetRootAsync(cancellationToken).ConfigureAwait(false), await tree.GetTextAsync(cancellationToken).ConfigureAwait(false));
        var type = (ClassDeclarationSyntax)field.Parent!;
        var layout = WpfRefactoringLayout.For(text, root, type);
        var (nl, indent) = (layout.NewLine, WpfRefactoringLayout.Indentation(text, field.GetFirstToken().SpanStart));
        var (access, valueType, fieldName) = (WpfRefactoringSyntax.Accessibility(field.Modifiers), typeOf.Type.WithoutTrivia().ToString(), field.Declaration.Variables[0].Identifier.ValueText);
        var added = new List<MemberDeclarationSyntax>();
        if (attached is not { } methods)
            added.Add(WpfRefactoringSyntax.Member($"{indent}{access}{valueType} {name} {{ get => ({valueType})GetValue({fieldName}); set => SetValue({fieldName}, value); }}{nl}", tree));
        else
        {
            var element = ElementType(model.GetDeclaredSymbol(type, cancellationToken)!, model, field.SpanStart);
            if (methods.Get)
                added.Add(WpfRefactoringSyntax.Member($"{nl}{indent}{access}static {valueType} Get{name}({element} element) => ({valueType})element.GetValue({fieldName});{nl}", tree));
            if (methods.Set)
                added.Add(WpfRefactoringSyntax.Member($"{nl}{indent}{access}static void Set{name}({element} element, {valueType} value) => element.SetValue({fieldName}, value);{nl}", tree));
        }
        var index = type.Members.IndexOf(field) + 1;
        var changedRoot = root.ReplaceNode(type, type.WithMembers(type.Members.InsertRange(index, added)));
        return await WpfRefactoringSyntax.FinishAsync(document, changedRoot, layout, cancellationToken).ConfigureAwait(false);
    }
}
