using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace.WpfRefactorings;

/// <summary>The file's own line ending and indentation step, so that added code reads as if the file's author had typed it.</summary>
internal sealed record WpfRefactoringLayout(string NewLine, string Unit)
{
    public bool UseTabs => Unit.StartsWith('\t');

    public static WpfRefactoringLayout For(SourceText text, SyntaxNode root, TypeDeclarationSyntax type)
    {
        var newLine = root.DescendantTrivia().FirstOrDefault(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia)).ToString();
        if (newLine.Length == 0) newLine = Environment.NewLine;
        var typeIndent = Indentation(text, type.Keyword.SpanStart);
        var member = type.Members.Select(m => Indentation(text, m.GetFirstToken().SpanStart))
            .FirstOrDefault(m => m.Length > typeIndent.Length && m.StartsWith(typeIndent, StringComparison.Ordinal));
        return new(newLine, member is null ? Guess(text) : member[typeIndent.Length..]);
    }

    /// <summary>The whitespace that starts the line holding <paramref name="position"/>.</summary>
    public static string Indentation(SourceText text, int position)
    {
        var line = text.Lines.GetLineFromPosition(position);
        var end = line.Start;
        while (end < line.End && text[end] is ' ' or '\t') end++;
        return text.ToString(TextSpan.FromBounds(line.Start, end));
    }

    // A type with no members on their own lines: take the step from the first indented line of the file.
    private static string Guess(SourceText text)
    {
        foreach (var line in text.Lines)
        {
            var indent = Indentation(text, line.Start);
            if (indent.Length == 0 || line.End == line.Start + indent.Length) continue;
            return indent[0] == '\t' ? "\t" : indent.Length is >= 2 and <= 8 && !indent.Contains('\t') ? indent : "    ";
        }
        return "    ";
    }
}

/// <summary>Syntax shared by the WPF refactorings: finding what the caret is on, and writing members in the file's own style.</summary>
internal static class WpfRefactoringSyntax
{
    /// <summary>The property declaration the caret is on, but not one inside a method or accessor body of another member.</summary>
    public static PropertyDeclarationSyntax? PropertyAt(SyntaxNode root, TextSpan span)
    {
        var token = root.FindToken(span.Start);
        return token.Parent?.FirstAncestorOrSelf<MemberDeclarationSyntax>() is PropertyDeclarationSyntax property && span.End <= property.FullSpan.End ? property : null;
    }

    public static FieldDeclarationSyntax? FieldAt(SyntaxNode root, TextSpan span)
    {
        var token = root.FindToken(span.Start);
        return token.Parent?.FirstAncestorOrSelf<MemberDeclarationSyntax>() is FieldDeclarationSyntax field && span.End <= field.FullSpan.End ? field : null;
    }

    /// <summary>The class whose name the caret is on.</summary>
    public static ClassDeclarationSyntax? ClassNameAt(SyntaxNode root, TextSpan span)
    {
        var token = root.FindToken(span.Start);
        return token.IsKind(SyntaxKind.IdentifierToken) && token.Parent is ClassDeclarationSyntax type && type.Identifier == token ? type : null;
    }

    /// <summary>
    /// A <c>{ get; set; }</c> property of a class that a refactoring may give a body: not static, abstract, virtual, override,
    /// required, partial or extern, not init-only, get-only or already implemented, and not in a struct, record or interface.
    /// </summary>
    public static bool IsPlainAutoProperty(PropertyDeclarationSyntax property)
    {
        if (property.Parent is not ClassDeclarationSyntax || property.ExpressionBody is not null || property.ExplicitInterfaceSpecifier is not null
            || property.Type is RefTypeSyntax || property.AccessorList is not { Accessors.Count: 2 } list) return false;
        if (property.Modifiers.Any(m => m.Kind() is SyntaxKind.StaticKeyword or SyntaxKind.AbstractKeyword or SyntaxKind.VirtualKeyword or SyntaxKind.OverrideKeyword
            or SyntaxKind.RequiredKeyword or SyntaxKind.PartialKeyword or SyntaxKind.ExternKeyword or SyntaxKind.SealedKeyword)) return false;
        var getter = list.Accessors.FirstOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration));
        var setter = list.Accessors.FirstOrDefault(a => a.IsKind(SyntaxKind.SetAccessorDeclaration));
        return getter is { Body: null, ExpressionBody: null, Modifiers.Count: 0 } && setter is { Body: null, ExpressionBody: null };
    }

    public static AccessorDeclarationSyntax Setter(PropertyDeclarationSyntax property) => property.AccessorList!.Accessors.First(a => a.IsKind(SyntaxKind.SetAccessorDeclaration));

    /// <summary>The accessibility keywords of a declaration, each followed by a space ("" when it has none).</summary>
    public static string Accessibility(SyntaxTokenList modifiers) =>
        string.Concat(modifiers.Where(m => SyntaxFacts.IsAccessibilityModifier(m.Kind())).Select(m => m.Text + " "));

    /// <summary>
    /// Splits a member's leading trivia into the blank lines that part it from the member above, and the rest (comments,
    /// documentation, directives and the indentation). Code inserted above the member takes the first part; the comments stay with the member.
    /// </summary>
    public static (SyntaxTriviaList Separation, SyntaxTriviaList Remainder) SplitLeading(SyntaxTriviaList trivia)
    {
        var first = 0;
        while (first < trivia.Count && trivia[first].Kind() is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia) first++;
        var cut = first;
        while (cut > 0 && trivia[cut - 1].IsKind(SyntaxKind.WhitespaceTrivia)) cut--;
        return (SyntaxFactory.TriviaList(trivia.Take(cut)), SyntaxFactory.TriviaList(trivia.Skip(cut)));
    }

    /// <summary>Parses one member written out in full, indentation and line endings included, and marks it as added.</summary>
    public static MemberDeclarationSyntax Member(string text, SyntaxTree tree)
    {
        var member = SyntaxFactory.ParseMemberDeclaration(text, options: tree.Options);
        if (member is null || member.ContainsDiagnostics) throw new InvalidOperationException("The generated member could not be read back: " + text);
        return Added(member);
    }

    public static T Added<T>(T node) where T : SyntaxNode => node.WithAdditionalAnnotations(Formatter.Annotation, Simplifier.Annotation);

    /// <summary>Gives each accessor of an auto-property an expression body, and drops the initializer (its trailing comment stays).</summary>
    public static PropertyDeclarationSyntax WithExpressionAccessors(PropertyDeclarationSyntax property, string getter, string setter)
    {
        var list = property.AccessorList!;
        var accessors = list.Accessors.Select(accessor => Added(accessor.WithKeyword(accessor.Keyword.WithTrailingTrivia())
            .WithExpressionBody(SyntaxFactory.ArrowExpressionClause(
                SyntaxFactory.Token(SyntaxKind.EqualsGreaterThanToken).WithLeadingTrivia(SyntaxFactory.Space).WithTrailingTrivia(SyntaxFactory.Space),
                SyntaxFactory.ParseExpression(accessor.IsKind(SyntaxKind.GetAccessorDeclaration) ? getter : setter)))));
        return WithoutInitializer(property.WithAccessorList(list.WithAccessors(SyntaxFactory.List(accessors))), property);
    }

    /// <summary>Replaces the accessors with a getter and a setter whose body is <paramref name="statements"/>, laid out on their own lines.</summary>
    public static PropertyDeclarationSyntax WithBlockSetter(PropertyDeclarationSyntax property, string getter, IEnumerable<string> statements, string indent, WpfRefactoringLayout layout)
    {
        var (nl, inner) = (layout.NewLine, indent + layout.Unit);
        var setter = Accessibility(Setter(property).Modifiers);
        var text = $"int P{nl}{indent}{{{nl}{inner}get => {getter};{nl}{inner}{setter}set{nl}{inner}{{{nl}"
            + string.Concat(statements.Select(statement => inner + layout.Unit + statement + nl)) + $"{inner}}}{nl}{indent}}}";
        var parsed = (PropertyDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(text, options: property.SyntaxTree.Options)!;
        var list = Added(parsed.AccessorList!);
        var result = property.WithIdentifier(property.Identifier.WithTrailingTrivia(SyntaxFactory.EndOfLine(nl))).WithAccessorList(list);
        return WithoutInitializer(result, property);
    }

    private static PropertyDeclarationSyntax WithoutInitializer(PropertyDeclarationSyntax result, PropertyDeclarationSyntax original)
    {
        var trailing = original.Initializer is null ? original.AccessorList!.CloseBraceToken.TrailingTrivia : original.SemicolonToken.TrailingTrivia;
        var list = result.AccessorList!;
        return result.WithInitializer(null).WithSemicolonToken(default).WithAccessorList(list.WithCloseBraceToken(list.CloseBraceToken.WithTrailingTrivia(trailing)));
    }

    /// <summary>The initializer as the field declaration needs it (" = value"), or "".</summary>
    public static string Initializer(PropertyDeclarationSyntax property) => property.Initializer is { } initializer ? " = " + initializer.Value : "";

    /// <summary>
    /// Adds <c>using</c> directives where the file keeps its others: among the compilation unit's, else among those of the first
    /// namespace that has some, else at the top. Each goes before the first directive that sorts after it, System first.
    /// </summary>
    public static SyntaxNode AddUsings(SyntaxNode root, IEnumerable<string> namespaces, WpfRefactoringLayout layout)
    {
        if (root is not CompilationUnitSyntax unit) return root;
        var holder = unit.Usings.Count > 0 ? null : unit.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault(n => n.Usings.Count > 0);
        var usings = holder?.Usings ?? unit.Usings;
        var added = false;
        foreach (var name in namespaces.Distinct(StringComparer.Ordinal).Order(UsingOrder.Instance))
        {
            if (usings.Any(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None) && u.Name?.ToString() == name)) continue;
            usings = Insert(usings, name, layout.NewLine);
            added = true;
        }
        if (!added) return root;
        if (holder is not null) return root.ReplaceNode(holder, holder.WithUsings(usings));
        if (unit.Usings.Count == 0 && unit.Members.Count > 0)
        {
            // The first using of the file: a blank line between it and what follows.
            var first = unit.Members[0];
            unit = unit.ReplaceNode(first, first.WithLeadingTrivia(first.GetLeadingTrivia().Insert(0, SyntaxFactory.EndOfLine(layout.NewLine))));
        }
        return unit.WithUsings(usings);
    }

    private static SyntaxList<UsingDirectiveSyntax> Insert(SyntaxList<UsingDirectiveSyntax> usings, string name, string newLine)
    {
        var directive = SyntaxFactory.ParseCompilationUnit($"using {name};{newLine}").Usings[0].WithAdditionalAnnotations(Formatter.Annotation);
        if (usings.Count == 0) return usings.Add(directive);
        var plain = usings.Select((u, i) => (u, i)).Where(p => p.u.Alias is null && p.u.StaticKeyword.IsKind(SyntaxKind.None) && p.u.GlobalKeyword.IsKind(SyntaxKind.None)).ToArray();
        var index = plain.FirstOrDefault(p => UsingOrder.Instance.Compare(p.u.Name?.ToString() ?? "", name) > 0) is { u: not null } after ? after.i
            : plain.Length > 0 ? plain[^1].i + 1 : usings.Count;
        if (index == 0)
        {
            // The file header stays at the top of the file, above the new first directive.
            var old = usings[0];
            return usings.Replace(old, old.WithLeadingTrivia(IndentOf(old))).Insert(0, directive.WithLeadingTrivia(old.GetLeadingTrivia()));
        }
        return usings.Insert(index, directive.WithLeadingTrivia(IndentOf(usings[Math.Min(index, usings.Count - 1)])));
    }

    private static SyntaxTriviaList IndentOf(SyntaxNode node) =>
        SyntaxFactory.TriviaList(node.GetLeadingTrivia().Reverse().TakeWhile(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).Reverse());

    /// <summary>System namespaces first, then the rest, each in ordinal order: the order Visual Studio's Sort usings gives.</summary>
    private sealed class UsingOrder : IComparer<string>
    {
        public static readonly UsingOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var (a, b) = (IsSystem(x ?? ""), IsSystem(y ?? ""));
            return a != b ? (a ? -1 : 1) : string.CompareOrdinal(x, y);
        }

        private static bool IsSystem(string name) => name == "System" || name.StartsWith("System.", StringComparison.Ordinal);
    }

    /// <summary>
    /// Simplifies and formats only what the refactoring added, with the file's own indentation and line ending, then removes the
    /// marks so that later clean-up with the workspace's defaults cannot touch the code a second time.
    /// </summary>
    public static async Task<Document> FinishAsync(Document document, SyntaxNode root, WpfRefactoringLayout layout, CancellationToken cancellationToken)
    {
        var changed = await Simplifier.ReduceAsync(document.WithSyntaxRoot(root), Simplifier.Annotation, null, cancellationToken).ConfigureAwait(false);
        var options = changed.Project.Solution.Options
            .WithChangedOption(FormattingOptions.UseTabs, LanguageNames.CSharp, layout.UseTabs)
            .WithChangedOption(FormattingOptions.TabSize, LanguageNames.CSharp, layout.UseTabs ? 4 : layout.Unit.Length)
            .WithChangedOption(FormattingOptions.IndentationSize, LanguageNames.CSharp, layout.UseTabs ? 4 : layout.Unit.Length)
            .WithChangedOption(FormattingOptions.NewLine, LanguageNames.CSharp, layout.NewLine);
        changed = await Formatter.FormatAsync(changed, Formatter.Annotation, options, cancellationToken).ConfigureAwait(false);
        var formatted = (await changed.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
        var marked = formatted.GetAnnotatedNodesAndTokens(Formatter.Annotation).Concat(formatted.GetAnnotatedNodesAndTokens(Simplifier.Annotation)).ToArray();
        var clean = formatted.ReplaceSyntax(
            marked.Where(n => n.IsNode).Select(n => n.AsNode()!).Distinct(), (_, node) => node.WithoutAnnotations(Formatter.Annotation).WithoutAnnotations(Simplifier.Annotation),
            marked.Where(n => n.IsToken).Select(n => n.AsToken()).Distinct(), (_, token) => token.WithoutAnnotations(Formatter.Annotation).WithoutAnnotations(Simplifier.Annotation),
            [], (_, trivia) => trivia);
        return changed.WithSyntaxRoot(clean);
    }
}

/// <summary>Questions about types that the WPF refactorings ask of the semantic model.</summary>
internal static class WpfRefactoringSymbols
{
    /// <summary>Type names as code inside the file would write them, without nullable reference annotations (which <c>typeof</c> refuses).</summary>
    public static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.MinimallyQualifiedFormat
        .RemoveMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static bool DerivesFrom(ITypeSymbol? type, string fullName)
    {
        for (var current = type; current is not null; current = current.BaseType)
            if (current.ToDisplayString() == fullName) return true;
        return false;
    }

    public static bool Implements(ITypeSymbol type, string fullName) => type.AllInterfaces.Any(i => i.ToDisplayString() == fullName);

    /// <summary>Whether the type or one of its base types has a member of this name.</summary>
    public static bool HasMember(ITypeSymbol type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
            if (!current.GetMembers(name.TrimStart('@')).IsEmpty) return true;
        return false;
    }

    /// <summary>The namespaces among <paramref name="needs"/> whose type is not in scope at <paramref name="position"/>.</summary>
    public static IReadOnlyList<string> MissingNamespaces(SemanticModel model, int position, params (string Namespace, string Type)[] needs) =>
        [.. needs.Where(need => !model.LookupNamespacesAndTypes(position, name: need.Type).Any(symbol => symbol.ContainingNamespace?.ToDisplayString() == need.Namespace))
            .Select(need => need.Namespace).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The name a backing field for <paramref name="property"/> gets in this type: <c>_name</c>, <c>m_name</c> or <c>name</c>,
    /// whichever its instance fields mostly use, and <c>_name</c> when it has none or when the bare name would be <c>value</c> or <c>field</c>. Keywords are escaped.
    /// </summary>
    public static string BackingFieldName(INamedTypeSymbol type, string property)
    {
        var names = type.GetMembers().OfType<IFieldSymbol>().Where(f => f is { IsStatic: false, IsConst: false, IsImplicitlyDeclared: false, CanBeReferencedByName: true })
            .Select(f => f.Name).ToArray();
        var prefixedM = names.Count(n => n.StartsWith("m_", StringComparison.Ordinal));
        var underscore = names.Count(n => n.StartsWith('_'));
        var bare = names.Count(n => n.Length > 0 && char.IsLower(n[0]) && !n.StartsWith("m_", StringComparison.Ordinal));
        var camel = char.ToLowerInvariant(property[0]) + property[1..];
        if (prefixedM > underscore && prefixedM >= bare) return "m_" + camel;
        // Inside the accessors "value" is the setter's parameter and "field" the property's own backing field, and they would hide a field of that name.
        if (bare > underscore && bare > prefixedM && camel is not ("value" or "field")) return SyntaxFacts.GetKeywordKind(camel) == SyntaxKind.None ? camel : "@" + camel;
        return "_" + camel;
    }
}
