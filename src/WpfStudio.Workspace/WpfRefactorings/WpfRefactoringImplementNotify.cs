using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace.WpfRefactorings;

/// <summary>
/// "Implement INotifyPropertyChanged in 'Name'": on the name of a class that does not implement it, adds the interface, the
/// event, <c>OnPropertyChanged</c> and <c>SetProperty&lt;T&gt;</c> at the end of the class, and the usings they need.
/// </summary>
internal sealed class WpfRefactoringImplementNotify : CodeRefactoringProvider
{
    public override async Task ComputeRefactoringsAsync(CodeRefactoringContext context)
    {
        var (document, cancellationToken) = (context.Document, context.CancellationToken);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || WpfRefactoringSyntax.ClassNameAt(root, context.Span) is not { OpenBraceToken.RawKind: not 0 } type
            || type.Modifiers.Any(SyntaxKind.StaticKeyword)) return;
        var model = await WpfRefactoringCatalog.SemanticModelAsync(document, cancellationToken).ConfigureAwait(false);
        if (model?.GetDeclaredSymbol(type, cancellationToken) is not { } symbol || WpfRefactoringSymbols.Implements(symbol, WpfRefactoringRaise.NotifyInterface)
            || symbol.AllInterfaces.Concat([symbol]).Any(t => t.TypeKind == TypeKind.Error)) return;
        if (new[] { "PropertyChanged", "OnPropertyChanged", "SetProperty" }.Any(name => WpfRefactoringSymbols.HasMember(symbol, name))) return;
        var title = $"Implement INotifyPropertyChanged in '{symbol.Name}'";
        context.RegisterRefactoring(CodeAction.Create(title, token => ImplementAsync(document, type, symbol, model, token), title));
    }

    private static async Task<Document> ImplementAsync(Document document, ClassDeclarationSyntax type, INamedTypeSymbol symbol, SemanticModel model, CancellationToken cancellationToken)
    {
        var tree = type.SyntaxTree;
        var (root, text) = (await tree.GetRootAsync(cancellationToken).ConfigureAwait(false), await tree.GetTextAsync(cancellationToken).ConfigureAwait(false));
        var layout = WpfRefactoringLayout.For(text, root, type);
        var nl = layout.NewLine;
        var typeIndent = WpfRefactoringLayout.Indentation(text, type.Keyword.SpanStart);
        var indent = typeIndent + layout.Unit;
        var position = type.OpenBraceToken.SpanStart;
        var q = model.GetNullableContext(position).AnnotationsEnabled() ? "?" : "";
        var t = symbol.GetTypeMembers().Any(m => m.Name == "T") || AllTypeParameters(symbol).Any(p => p.Name == "T") ? "TValue" : "T";
        var (onChanged, setProperty) = symbol.IsSealed ? ("private ", "private ") : ("protected virtual ", "protected ");
        var body = indent + layout.Unit;
        string[] texts =
        [
            $"{indent}public event PropertyChangedEventHandler{q} PropertyChanged;{nl}",
            $"{nl}{indent}{onChanged}void OnPropertyChanged([CallerMemberName] string{q} propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));{nl}",
            $"{nl}{indent}{setProperty}bool SetProperty<{t}>(ref {t} field, {t} value, [CallerMemberName] string{q} propertyName = null){nl}{indent}{{{nl}"
                + $"{body}if (EqualityComparer<{t}>.Default.Equals(field, value)) return false;{nl}{body}field = value;{nl}{body}OnPropertyChanged(propertyName);{nl}{body}return true;{nl}{indent}}}{nl}",
        ];
        var added = texts.Select(member => WpfRefactoringSyntax.Member(member, tree)).ToList();
        var changed = type;
        if (type.Members.Count == 0)
        {
            // "class C { }": the braces go onto lines of their own.
            if (text.Lines.GetLineFromPosition(type.OpenBraceToken.SpanStart).LineNumber == text.Lines.GetLineFromPosition(type.CloseBraceToken.SpanStart).LineNumber)
                changed = changed.WithOpenBraceToken(type.OpenBraceToken.WithTrailingTrivia(SyntaxFactory.EndOfLine(nl)))
                    .WithCloseBraceToken(type.CloseBraceToken.WithLeadingTrivia(SyntaxFactory.Whitespace(typeIndent)));
        }
        else added[0] = added[0].WithLeadingTrivia(added[0].GetLeadingTrivia().Insert(0, SyntaxFactory.EndOfLine(nl)));
        changed = WithInterface(changed.WithMembers(changed.Members.AddRange(added)));
        var changedRoot = root.ReplaceNode(type, changed);
        changedRoot = WpfRefactoringSyntax.AddUsings(changedRoot, WpfRefactoringSymbols.MissingNamespaces(model, position,
            ("System.ComponentModel", "INotifyPropertyChanged"), ("System.Runtime.CompilerServices", "CallerMemberNameAttribute"), ("System.Collections.Generic", "EqualityComparer")), layout);
        return await WpfRefactoringSyntax.FinishAsync(document, changedRoot, layout, cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<ITypeParameterSymbol> AllTypeParameters(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
            foreach (var parameter in current.TypeParameters) yield return parameter;
    }

    // ": INotifyPropertyChanged" after the name (or the primary constructor), or ", INotifyPropertyChanged" after the last base type.
    private static ClassDeclarationSyntax WithInterface(ClassDeclarationSyntax type)
    {
        var name = SyntaxFactory.SimpleBaseType(SyntaxFactory.IdentifierName("INotifyPropertyChanged"));
        if (type.BaseList is { } list)
        {
            var last = list.Types[^1];
            var types = list.Types.Replace(last, last.WithoutTrailingTrivia())
                .Add(name.WithLeadingTrivia(SyntaxFactory.Space).WithTrailingTrivia(last.GetTrailingTrivia()));
            return type.WithBaseList(list.WithTypes(types));
        }
        var before = type.ParameterList?.GetLastToken() ?? type.TypeParameterList?.GetLastToken() ?? type.Identifier;
        var trailing = before.TrailingTrivia;
        var withoutTrailing = type.ReplaceToken(before, before.WithTrailingTrivia());
        var baseList = SyntaxFactory.BaseList(SyntaxFactory.Token(SyntaxKind.ColonToken).WithLeadingTrivia(SyntaxFactory.Space).WithTrailingTrivia(SyntaxFactory.Space),
            SyntaxFactory.SingletonSeparatedList<BaseTypeSyntax>(name.WithTrailingTrivia(trailing)));
        return withoutTrailing.WithBaseList(baseList);
    }
}
