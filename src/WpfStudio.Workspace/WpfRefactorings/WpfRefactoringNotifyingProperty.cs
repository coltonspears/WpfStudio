using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace.WpfRefactorings;

/// <summary>How a class raises <c>PropertyChanged</c>, found by the shape of its members rather than their names.</summary>
internal enum WpfRefactoringRaiseShape { SetProperty, NotifyMethod, Event }

/// <param name="PassName">Whether the call needs <c>nameof(Name)</c>: false when the parameter is <c>[CallerMemberName]</c>.</param>
internal sealed record WpfRefactoringRaise(WpfRefactoringRaiseShape Shape, string Method, bool PassName)
{
    public const string NotifyInterface = "System.ComponentModel.INotifyPropertyChanged";
    private const string CallerMemberName = "System.Runtime.CompilerServices.CallerMemberNameAttribute";

    /// <summary>
    /// In this order: an accessible <c>SetProperty&lt;T&gt;(ref T field, T value, …)</c>; else an accessible method that takes the
    /// property name (its parameter is <c>[CallerMemberName]</c> or called <c>propertyName</c>, or the method's name says
    /// PropertyChanged); else the class's own field-like <c>PropertyChanged</c> event. Null when the class has none of them.
    /// </summary>
    public static WpfRefactoringRaise? Find(INamedTypeSymbol type, SemanticModel model, int position)
    {
        if (!WpfRefactoringSymbols.Implements(type, NotifyInterface)) return null;
        var methods = new List<IMethodSymbol>();
        for (var current = type; current is not null; current = current.BaseType)
            methods.AddRange(current.GetMembers().OfType<IMethodSymbol>().Where(m => m is { MethodKind: MethodKind.Ordinary, IsStatic: false } && model.IsAccessible(position, m)));
        foreach (var method in methods)
        {
            if (method.TypeParameters.Length != 1 || method.Parameters.Length < 2) continue;
            var (field, value, t) = (method.Parameters[0], method.Parameters[1], method.TypeParameters[0]);
            if (field.RefKind != RefKind.Ref || !SymbolEqualityComparer.Default.Equals(field.Type, t) || value.RefKind != RefKind.None || !SymbolEqualityComparer.Default.Equals(value.Type, t)) continue;
            if (TakesName(method.Parameters.Skip(2).ToArray()) is { } passName) return new(WpfRefactoringRaiseShape.SetProperty, method.Name, passName);
        }
        foreach (var method in methods.Where(m => m.TypeParameters.IsEmpty && m.Parameters.Length > 0 && !m.Name.Contains("Changing", StringComparison.Ordinal))
            .OrderBy(m => m.Name.Contains("PropertyChanged", StringComparison.Ordinal) ? 0 : 1))
        {
            var first = method.Parameters[0];
            if (first.Type.SpecialType != SpecialType.System_String || first.RefKind != RefKind.None || method.Parameters.Skip(1).Any(p => !p.IsOptional)) continue;
            var caller = IsCallerMemberName(first);
            if (caller || first.Name == "propertyName" || method.Name.Contains("PropertyChanged", StringComparison.Ordinal))
                return new(WpfRefactoringRaiseShape.NotifyMethod, method.Name, !caller);
        }
        return type.GetMembers("PropertyChanged").OfType<IEventSymbol>().Any(e => !e.IsStatic && e.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is VariableDeclaratorSyntax))
            ? new(WpfRefactoringRaiseShape.Event, "PropertyChanged", true) : null;
    }

    // After (ref T field, T value): nothing required but the name. Null when the rest cannot be satisfied.
    private static bool? TakesName(IParameterSymbol[] rest)
    {
        if (rest.Length == 0) return false;
        if (rest[0].Type.SpecialType != SpecialType.System_String || rest.Skip(1).Any(p => !p.IsOptional)) return rest.All(p => p.IsOptional) ? false : null;
        return !IsCallerMemberName(rest[0]);
    }

    private static bool IsCallerMemberName(IParameterSymbol parameter) => parameter.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == CallerMemberName);
}

/// <summary>
/// "Convert 'Name' to a notifying property": an auto-property of a class that implements INotifyPropertyChanged gets a backing
/// field and a setter that raises the event the way the class already does. On the class name, "Convert every auto-property"
/// does the same for all of them.
/// </summary>
internal sealed class WpfRefactoringNotifyingProperty : CodeRefactoringProvider
{
    public override async Task ComputeRefactoringsAsync(CodeRefactoringContext context)
    {
        var (document, cancellationToken) = (context.Document, context.CancellationToken);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null) return;
        var property = WpfRefactoringSyntax.PropertyAt(root, context.Span);
        var type = property is null ? WpfRefactoringSyntax.ClassNameAt(root, context.Span) : null;
        if (property is not null && !WpfRefactoringSyntax.IsPlainAutoProperty(property)) return;
        if (property is null && (type is null || type.Members.OfType<PropertyDeclarationSyntax>().Count(WpfRefactoringSyntax.IsPlainAutoProperty) < 2)) return;
        var model = await WpfRefactoringCatalog.SemanticModelAsync(document, cancellationToken).ConfigureAwait(false);
        if (model is null) return;
        if (property is not null)
        {
            if (Plan(model, [property], cancellationToken) is not { Properties: [var single] } plan) return;
            var title = $"Convert '{single.Symbol.Name}' to a notifying property";
            context.RegisterRefactoring(CodeAction.Create(title, token => ConvertAsync(document, plan, token), title));
        }
        else if (Plan(model, [.. type!.Members.OfType<PropertyDeclarationSyntax>().Where(WpfRefactoringSyntax.IsPlainAutoProperty)], cancellationToken) is { Properties.Count: >= 2 } plan)
        {
            var title = $"Convert every auto-property of '{type.Identifier.ValueText}' to a notifying property";
            context.RegisterRefactoring(CodeAction.Create(title, token => ConvertAsync(document, plan, token), title));
        }
    }

    private sealed record Target(PropertyDeclarationSyntax Syntax, IPropertySymbol Symbol, string Field);
    private sealed record Conversion(SemanticModel Model, WpfRefactoringRaise Raise, IReadOnlyList<Target> Properties);

    // The properties that can be converted, each with a backing field name nothing else in the type uses.
    private static Conversion? Plan(SemanticModel model, IReadOnlyList<PropertyDeclarationSyntax> properties, CancellationToken cancellationToken)
    {
        if (properties.Count == 0 || model.GetDeclaredSymbol(properties[0].Parent!, cancellationToken) is not INamedTypeSymbol type
            || WpfRefactoringRaise.Find(type, model, properties[0].SpanStart) is not { } raise) return null;
        var targets = new List<Target>();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in properties)
        {
            if (model.GetDeclaredSymbol(property, cancellationToken) is not IPropertySymbol symbol || symbol.Type.TypeKind == TypeKind.Error) continue;
            var field = WpfRefactoringSymbols.BackingFieldName(type, symbol.Name);
            if (WpfRefactoringSymbols.HasMember(type, field) || !taken.Add(field)) continue;
            targets.Add(new(property, symbol, field));
        }
        return new(model, raise, targets);
    }

    private static async Task<Document> ConvertAsync(Document document, Conversion plan, CancellationToken cancellationToken)
    {
        var first = plan.Properties[0].Syntax;
        var tree = first.SyntaxTree;
        var (root, text) = (await tree.GetRootAsync(cancellationToken).ConfigureAwait(false), await tree.GetTextAsync(cancellationToken).ConfigureAwait(false));
        var type = (ClassDeclarationSyntax)first.Parent!;
        var layout = WpfRefactoringLayout.For(text, root, type);
        var members = new List<MemberDeclarationSyntax>();
        foreach (var member in type.Members)
        {
            if (plan.Properties.FirstOrDefault(p => p.Syntax == member) is not { } target)
            {
                members.Add(member);
                continue;
            }
            var (property, name, field) = (target.Syntax, target.Symbol.Name, target.Field);
            var indent = WpfRefactoringLayout.Indentation(text, property.GetFirstToken().SpanStart);
            var typeText = property.Type.WithoutTrivia().ToString();
            var (separation, rest) = WpfRefactoringSyntax.SplitLeading(property.GetLeadingTrivia());
            var backing = WpfRefactoringSyntax.Member($"{indent}private {typeText} {field}{WpfRefactoringSyntax.Initializer(property)};{layout.NewLine}", tree);
            members.Add(backing.WithLeadingTrivia(separation.AddRange(backing.GetLeadingTrivia())));
            var nameOf = $"nameof({name})";
            var raise = plan.Raise;
            members.Add((raise.Shape switch
            {
                WpfRefactoringRaiseShape.SetProperty => WpfRefactoringSyntax.WithExpressionAccessors(property, field,
                    $"{raise.Method}(ref {field}, value{(raise.PassName ? ", " + nameOf : "")})"),
                _ => WpfRefactoringSyntax.WithBlockSetter(property, field,
                    [$"if (EqualityComparer<{typeText}>.Default.Equals({field}, value)) return;", $"{field} = value;",
                     raise.Shape == WpfRefactoringRaiseShape.Event ? $"PropertyChanged?.Invoke(this, new PropertyChangedEventArgs({nameOf}));"
                        : $"{raise.Method}({(raise.PassName ? nameOf : "")});"], indent, layout),
            }).WithLeadingTrivia(rest));
        }
        var changedRoot = root.ReplaceNode(type, type.WithMembers([.. members]));
        var position = first.SpanStart;
        var missing = plan.Raise.Shape switch
        {
            WpfRefactoringRaiseShape.SetProperty => [],
            WpfRefactoringRaiseShape.NotifyMethod => WpfRefactoringSymbols.MissingNamespaces(plan.Model, position, ("System.Collections.Generic", "EqualityComparer")),
            _ => WpfRefactoringSymbols.MissingNamespaces(plan.Model, position, ("System.Collections.Generic", "EqualityComparer"), ("System.ComponentModel", "PropertyChangedEventArgs")),
        };
        changedRoot = WpfRefactoringSyntax.AddUsings(changedRoot, missing, layout);
        return await WpfRefactoringSyntax.FinishAsync(document, changedRoot, layout, cancellationToken).ConfigureAwait(false);
    }
}
