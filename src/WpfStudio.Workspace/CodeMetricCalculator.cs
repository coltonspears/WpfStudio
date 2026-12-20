using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Measures a project's C# code the way Visual Studio's Calculate Code Metrics does, per type and per member, from Roslyn's
/// syntax and semantic model. Generated code is left out: generated file names, files under a build's obj folder, files with an
/// auto-generated header and files an .editorconfig marks as generated. Adding the numbers up is the caller's
/// (<c>WpfStudio.Core.CodeMetrics.CodeMetricTree</c>).
/// </summary>
/// <remarks>
/// Cyclomatic complexity is one per method, and one per accessor of a property, indexer or event, plus one for each
/// <c>if</c> (an <c>else if</c> is another <c>if</c>), <c>case</c> label (not <c>default</c>), switch expression arm (not a
/// discard arm), loop, <c>catch</c>, <c>&amp;&amp;</c>, <c>||</c>, <c>?:</c>, <c>??</c>, <c>??=</c> and <c>?.</c>. Lambdas and local
/// functions add their decisions to the member they are in. Executable lines are the distinct lines on which a statement
/// (not a block), an expression body or a constructor initializer starts.
/// </remarks>
internal static class CodeMetricCalculator
{
    private static readonly SymbolDisplayFormat MemberFormat = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat TypeFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    private static readonly SymbolDisplayFormat CoupledFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    public static async Task<CodeMetricsResult> MeasureAsync(Project project, string? onlyFile, long generation, CancellationToken token)
    {
        string projectPath = project.FilePath ?? project.Name;
        if (project.Language != LanguageNames.CSharp)
            return new(generation, false, projectPath, project.Name, [], [], Status: $"{project.Name} is not a C# project, so it has no code metrics.");
        var documents = project.Documents.Where(document => document.FilePath is not null && document.SourceCodeKind == SourceCodeKind.Regular
            && (onlyFile is null || string.Equals(Path.GetFullPath(document.FilePath), onlyFile, StringComparison.OrdinalIgnoreCase))).ToArray();
        var measured = new DocumentMeasure?[documents.Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, documents.Length),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = token },
            async (index, cancel) => measured[index] = await MeasureDocumentAsync(documents[index], cancel).ConfigureAwait(false)).ConfigureAwait(false);

        // Partial declarations become one type, in the order of the project's files, so the answer does not depend on timing.
        var types = new Dictionary<INamedTypeSymbol, TypeAccumulator>(SymbolEqualityComparer.Default);
        var order = new List<TypeAccumulator>();
        var table = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new List<string>();
        int files = 0, skipped = 0;
        foreach (var document in measured)
        {
            if (document is null)
            {
                skipped++;
                continue;
            }
            files++;
            foreach (var declaration in document.Declarations)
            {
                if (!types.TryGetValue(declaration.Symbol, out var type))
                {
                    types[declaration.Symbol] = type = new(declaration);
                    order.Add(type);
                }
                type.Complexity += declaration.Complexity;
                type.SourceLines += declaration.SourceLines;
                type.ExecutableLines += declaration.ExecutableLines;
                type.Coupling.UnionWith(declaration.Coupling);
                type.Members.AddRange(declaration.Members);
            }
        }
        var data = order.Select(type => new CodeMetricTypeData(type.First.Namespace, type.First.Name, type.First.Kind, type.First.Path, type.First.Line, type.First.Column,
            type.First.Depth, type.Complexity, type.SourceLines, type.ExecutableLines, Indexes(type.Coupling),
            [.. type.Members.Select(member => new CodeMetricMemberData(member.Name, member.Kind, member.Path, member.Line, member.Column, member.Complexity,
                member.SourceLines, member.ExecutableLines, member.Volume, Indexes(member.Coupling)))])).ToArray();
        return new(generation, true, projectPath, project.Name, data, names, files, skipped);

        int[] Indexes(HashSet<INamedTypeSymbol> coupled)
        {
            var indexes = new SortedSet<int>();
            foreach (var symbol in coupled)
            {
                var name = symbol.ToDisplayString(CoupledFormat);
                if (!table.TryGetValue(name, out var index))
                {
                    table[name] = index = names.Count;
                    names.Add(name);
                }
                indexes.Add(index);
            }
            return [.. indexes];
        }
    }

    // ------------------------------------------------------------------ One file

    /// <summary>Null for a generated file, which is left out.</summary>
    private static async Task<DocumentMeasure?> MeasureDocumentAsync(Document document, CancellationToken token)
    {
        var path = document.FilePath!;
        if (GeneratedPaths.IsIntermediate(path) || await CSharpCodeCleanup.IsGeneratedAsync(document, token).ConfigureAwait(false)) return null;
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
        if (root is null || model is null) return new([]);
        var declarations = new List<DeclarationMeasure>();
        foreach (var node in root.DescendantNodes(parent => parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax))
        {
            token.ThrowIfCancellationRequested();
            if (node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax && model.GetDeclaredSymbol(node, token) is INamedTypeSymbol symbol)
                declarations.Add(MeasureDeclaration((MemberDeclarationSyntax)node, symbol, model, path, token));
        }
        if (root is CompilationUnitSyntax unit && MeasureTopLevelStatements(unit, model, path, token) is { } program) declarations.Insert(0, program);
        return new(declarations);
    }

    /// <summary>
    /// A file's top-level statements, with the local functions among them, as the one member of the type the compiler puts its
    /// entry point in (<c>Program</c>), so a console project's entry point is measured like any method. A partial
    /// <c>Program</c> declared elsewhere is the same type.
    /// </summary>
    private static DeclarationMeasure? MeasureTopLevelStatements(CompilationUnitSyntax unit, SemanticModel model, string path, CancellationToken token)
    {
        var statements = unit.Members.OfType<GlobalStatementSyntax>().ToArray();
        if (statements.Length == 0) return null;
        var entry = model.GetDeclaredSymbol(unit, token) as IMethodSymbol ?? model.GetEnclosingSymbol(statements[0].Statement.SpanStart, token) as IMethodSymbol;
        if (entry?.ContainingType is not { } program) return null;
        var tree = unit.SyntaxTree;
        var code = new Code();
        foreach (var statement in statements) code.Add(statement, tree);
        var coupling = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        code.Couple(model, program, coupling, token);
        var (line, column) = Position(tree, statements[0].GetFirstToken());
        int sourceLines = Lines(tree, Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(statements[0].SpanStart, statements[^1].Span.End));
        var member = new MemberMeasure(TopLevelStatements, "Method", path, line, column, 1 + code.Complexity, sourceLines, code.Lines.Count, code.Volume(), coupling);
        return new(program, new(Namespace(program), program.ToDisplayString(TypeFormat), KindOf(program), path, line, column, Depth(program)),
            0, sourceLines, 0, new(SymbolEqualityComparer.Default), [member]);
    }

    /// <summary>The name a file's top-level statements are shown under.</summary>
    internal const string TopLevelStatements = "<top-level statements>";

    private static DeclarationMeasure MeasureDeclaration(MemberDeclarationSyntax declaration, INamedTypeSymbol symbol, SemanticModel model, string path, CancellationToken token)
    {
        var tree = declaration.SyntaxTree;
        var (line, column) = Position(tree, NameToken(declaration));
        // A nested type is a row of its own, so its lines are not counted twice.
        int sourceLines = Lines(tree, declaration.Span) - Nested(declaration).Sum(nested => Lines(tree, nested.Span));
        var coupling = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var own = new Code();
        var members = new List<MemberMeasure>();

        foreach (var attribute in declaration.AttributeLists) Couple(attribute, model, symbol, coupling, token);
        if (declaration is BaseTypeDeclarationSyntax { BaseList: { } bases })
        {
            Couple(bases, model, symbol, coupling, token);
            // A primary constructor's arguments to its base type run when the type is created.
            foreach (var arguments in bases.Types.OfType<PrimaryConstructorBaseTypeSyntax>()) own.Add(arguments.ArgumentList, tree);
        }
        if (declaration is TypeDeclarationSyntax { ParameterList: { } primary }) Couple(primary, model, symbol, coupling, token);
        if (declaration is DelegateDeclarationSyntax @delegate)
        {
            Couple(@delegate.ReturnType, model, symbol, coupling, token);
            Couple(@delegate.ParameterList, model, symbol, coupling, token);
        }

        if (declaration is TypeDeclarationSyntax type)
        {
            foreach (var member in type.Members)
            {
                token.ThrowIfCancellationRequested();
                switch (member)
                {
                    case BaseFieldDeclarationSyntax field:
                        // Fields are not rows; their types and initializers belong to the type.
                        foreach (var attribute in field.AttributeLists) Couple(attribute, model, symbol, coupling, token);
                        Couple(field.Declaration.Type, model, symbol, coupling, token);
                        foreach (var variable in field.Declaration.Variables)
                            if (variable.Initializer is { } initializer) own.Add(initializer.Value, tree);
                        break;
                    case PropertyDeclarationSyntax { Initializer: { } initializer } property:
                        own.Add(initializer.Value, tree);
                        if (MeasureMember(property, symbol, model, path, token) is { } measured) members.Add(measured);
                        break;
                    case BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax:
                        if (MeasureMember(member, symbol, model, path, token) is { } result) members.Add(result);
                        break;
                }
            }
        }
        own.Couple(model, symbol, coupling, token);
        return new(symbol, new(Namespace(symbol), symbol.ToDisplayString(TypeFormat), KindOf(symbol), path, line, column, Depth(symbol)),
            own.Complexity, sourceLines, own.Lines.Count, coupling, members);
    }

    private static MemberMeasure? MeasureMember(MemberDeclarationSyntax member, INamedTypeSymbol type, SemanticModel model, string path, CancellationToken token)
    {
        var symbol = model.GetDeclaredSymbol(member, token);
        // The declaration of a partial method or property is measured where it is implemented.
        if (symbol is IMethodSymbol { PartialImplementationPart: not null } or IPropertySymbol { PartialImplementationPart: not null }) return null;
        var tree = member.SyntaxTree;
        var code = new Code();
        int paths;
        string kind;
        switch (member)
        {
            case BaseMethodDeclarationSyntax method:
                paths = 1;
                kind = method switch { ConstructorDeclarationSyntax => "Constructor", DestructorDeclarationSyntax => "Destructor",
                    OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax => "Operator", _ => "Method" };
                code.Add(method.Body, tree);
                code.Add(method.ExpressionBody?.Expression, tree);
                if (method is ConstructorDeclarationSyntax { Initializer: { } initializer }) code.Add(initializer, tree);
                break;
            case BasePropertyDeclarationSyntax property:
                kind = property switch { IndexerDeclarationSyntax => "Indexer", EventDeclarationSyntax => "Event", _ => "Property" };
                var expressionBody = property switch { PropertyDeclarationSyntax p => p.ExpressionBody, IndexerDeclarationSyntax i => i.ExpressionBody, _ => null };
                // An expression-bodied property is a getter; otherwise every accessor is a way through.
                paths = expressionBody is not null ? 1 : property.AccessorList?.Accessors.Count ?? 0;
                code.Add(expressionBody?.Expression, tree);
                if (property.AccessorList is { } accessors)
                    foreach (var accessor in accessors.Accessors)
                    {
                        code.Add(accessor.Body, tree);
                        code.Add(accessor.ExpressionBody?.Expression, tree);
                    }
                break;
            default:
                return null;
        }
        var coupling = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var attribute in member.AttributeLists) Couple(attribute, model, type, coupling, token);
        switch (symbol)
        {
            case IMethodSymbol method:
                AddType(method.ReturnType, type, coupling);
                foreach (var parameter in method.Parameters) AddType(parameter.Type, type, coupling);
                break;
            case IPropertySymbol property:
                AddType(property.Type, type, coupling);
                foreach (var parameter in property.Parameters) AddType(parameter.Type, type, coupling);
                break;
            case IEventSymbol @event:
                AddType(@event.Type, type, coupling);
                break;
        }
        code.Couple(model, type, coupling, token);
        var (line, column) = Position(member.SyntaxTree, NameToken(member));
        var name = symbol?.ToDisplayString(MemberFormat) ?? NameToken(member).Text;
        return new(name, kind, path, line, column, paths + code.Complexity, Lines(tree, member.Span), code.Lines.Count, code.Volume(), coupling);
    }

    // ------------------------------------------------------------------ Code: complexity, executable lines, Halstead volume

    /// <summary>The code of one member, or of a type's initializers, and what it counts.</summary>
    private sealed class Code
    {
        private readonly List<SyntaxNode> _parts = [];
        public int Complexity { get; private set; }
        public HashSet<int> Lines { get; } = [];

        public void Add(SyntaxNode? part, SyntaxTree tree)
        {
            if (part is null) return;
            _parts.Add(part);
            if (part is ExpressionSyntax or ConstructorInitializerSyntax or ArgumentListSyntax) Lines.Add(Line(tree, part));
            foreach (var node in part.DescendantNodesAndSelf())
            {
                Complexity += Decisions(node);
                switch (node)
                {
                    case StatementSyntax statement when statement is not (BlockSyntax or EmptyStatementSyntax or LocalFunctionStatementSyntax):
                        Lines.Add(Line(tree, statement));
                        break;
                    case ArrowExpressionClauseSyntax arrow:
                        Lines.Add(Line(tree, arrow.Expression));
                        break;
                    case LambdaExpressionSyntax { ExpressionBody: { } body }:
                        Lines.Add(Line(tree, body));
                        break;
                }
            }
        }

        public void Couple(SemanticModel model, INamedTypeSymbol self, HashSet<INamedTypeSymbol> coupling, CancellationToken token)
        {
            foreach (var part in _parts) CodeMetricCalculator.Couple(part, model, self, coupling, token);
        }

        /// <summary>N log2 n over the tokens: names and literals are operands, every other token but braces, separators and closing brackets an operator.</summary>
        public double Volume()
        {
            int total = 0;
            var distinct = new HashSet<string>(StringComparer.Ordinal);
            foreach (var token in _parts.SelectMany(part => part.DescendantTokens()))
            {
                if (token.Kind() is SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken or SyntaxKind.SemicolonToken or SyntaxKind.CommaToken
                    or SyntaxKind.CloseParenToken or SyntaxKind.CloseBracketToken or SyntaxKind.EndOfFileToken || token.IsMissing) continue;
                total++;
                bool operand = token.IsKind(SyntaxKind.IdentifierToken) || token.IsKind(SyntaxKind.InterpolatedStringTextToken) || token.Parent is LiteralExpressionSyntax;
                distinct.Add((operand ? "1" : "0") + (operand ? token.ValueText : token.Text));
            }
            return distinct.Count < 2 ? 0 : total * Math.Log2(distinct.Count);
        }
    }

    private static int Decisions(SyntaxNode node) => node switch
    {
        IfStatementSyntax or ConditionalExpressionSyntax or WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax
            or CaseSwitchLabelSyntax or CasePatternSwitchLabelSyntax or CatchClauseSyntax or ConditionalAccessExpressionSyntax => 1,
        SwitchExpressionArmSyntax arm => arm.Pattern is DiscardPatternSyntax && arm.WhenClause is null ? 0 : 1,
        BinaryExpressionSyntax binary => binary.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or SyntaxKind.CoalesceExpression ? 1 : 0,
        AssignmentExpressionSyntax assignment => assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression) ? 1 : 0,
        _ => 0
    };

    // ------------------------------------------------------------------ Class coupling

    /// <summary>The types the syntax names or uses: written types, the types of expressions, and the types whose members it calls.</summary>
    private static void Couple(SyntaxNode syntax, SemanticModel model, INamedTypeSymbol self, HashSet<INamedTypeSymbol> coupling, CancellationToken token)
    {
        foreach (var node in syntax.DescendantNodesAndSelf())
        {
            if (node is not ExpressionSyntax expression) continue;
            token.ThrowIfCancellationRequested();
            var symbol = model.GetSymbolInfo(expression, token).Symbol;
            switch (symbol)
            {
                case ITypeSymbol named:
                    AddType(named, self, coupling);
                    break;
                case IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction }:
                    break;
                case IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol:
                    AddType(symbol.ContainingType, self, coupling);
                    break;
            }
            AddType(model.GetTypeInfo(expression, token).Type, self, coupling);
        }
    }

    private static void AddType(ITypeSymbol? type, INamedTypeSymbol self, HashSet<INamedTypeSymbol> coupling)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                AddType(array.ElementType, self, coupling);
                return;
            case IPointerTypeSymbol pointer:
                AddType(pointer.PointedAtType, self, coupling);
                return;
            case INamedTypeSymbol named when named.TypeKind != TypeKind.Error && !named.IsAnonymousType:
                if (named.IsTupleType)
                {
                    foreach (var element in named.TupleElements) AddType(element.Type, self, coupling);
                    return;
                }
                foreach (var argument in named.TypeArguments) AddType(argument, self, coupling);
                var definition = named.OriginalDefinition;
                // int? is int, and the C# keyword types are not coupling.
                if (definition.SpecialType is SpecialType.System_Nullable_T || IsPrimitive(definition.SpecialType)) return;
                if (!SymbolEqualityComparer.Default.Equals(definition, self.OriginalDefinition)) coupling.Add(definition);
                return;
        }
    }

    private static bool IsPrimitive(SpecialType type) => type is SpecialType.System_Object or SpecialType.System_Void or SpecialType.System_Boolean or SpecialType.System_Char
        or SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32
        or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Decimal or SpecialType.System_Single or SpecialType.System_Double
        or SpecialType.System_String or SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_ValueType;

    // ------------------------------------------------------------------ Types

    /// <summary>Classes count the classes above them up to and including object; other kinds of type have no depth.</summary>
    private static int? Depth(INamedTypeSymbol type)
    {
        if (type.TypeKind != TypeKind.Class) return null;
        int depth = 0;
        for (var parent = type.BaseType; parent is not null; parent = parent.BaseType) depth++;
        return depth;
    }

    private static string KindOf(INamedTypeSymbol type) => type switch
    {
        { IsRecord: true, TypeKind: TypeKind.Struct } => "Record struct",
        { IsRecord: true } => "Record",
        { TypeKind: TypeKind.Struct } => "Struct",
        { TypeKind: TypeKind.Interface } => "Interface",
        { TypeKind: TypeKind.Enum } => "Enum",
        { TypeKind: TypeKind.Delegate } => "Delegate",
        _ => "Class"
    };

    private static string Namespace(INamedTypeSymbol type) => type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : "";

    private static IEnumerable<MemberDeclarationSyntax> Nested(MemberDeclarationSyntax declaration) =>
        declaration is TypeDeclarationSyntax type ? type.Members.Where(member => member is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax) : [];

    private static SyntaxToken NameToken(MemberDeclarationSyntax member) => member switch
    {
        BaseTypeDeclarationSyntax type => type.Identifier,
        DelegateDeclarationSyntax @delegate => @delegate.Identifier,
        MethodDeclarationSyntax method => method.Identifier,
        ConstructorDeclarationSyntax constructor => constructor.Identifier,
        DestructorDeclarationSyntax destructor => destructor.Identifier,
        OperatorDeclarationSyntax @operator => @operator.OperatorToken,
        ConversionOperatorDeclarationSyntax conversion => conversion.Type.GetFirstToken(),
        PropertyDeclarationSyntax property => property.Identifier,
        EventDeclarationSyntax @event => @event.Identifier,
        IndexerDeclarationSyntax indexer => indexer.ThisKeyword,
        _ => member.GetFirstToken()
    };

    private static (int Line, int Column) Position(SyntaxTree tree, SyntaxToken token)
    {
        var position = tree.GetLineSpan(token.Span).StartLinePosition;
        return (position.Line + 1, position.Character + 1);
    }

    private static int Line(SyntaxTree tree, SyntaxNode node) => tree.GetLineSpan(node.Span).StartLinePosition.Line;

    private static int Lines(SyntaxTree tree, Microsoft.CodeAnalysis.Text.TextSpan span)
    {
        var lines = tree.GetLineSpan(span);
        return lines.EndLinePosition.Line - lines.StartLinePosition.Line + 1;
    }

    // ------------------------------------------------------------------ What one file adds

    private sealed record DocumentMeasure(List<DeclarationMeasure> Declarations);
    private sealed record TypeIdentity(string Namespace, string Name, string Kind, string Path, int Line, int Column, int? Depth);

    private sealed record DeclarationMeasure(INamedTypeSymbol Symbol, TypeIdentity Identity, int Complexity, int SourceLines, int ExecutableLines,
        HashSet<INamedTypeSymbol> Coupling, List<MemberMeasure> Members);

    private sealed record MemberMeasure(string Name, string Kind, string Path, int Line, int Column, int Complexity, int SourceLines, int ExecutableLines,
        double Volume, HashSet<INamedTypeSymbol> Coupling);

    private sealed class TypeAccumulator(DeclarationMeasure first)
    {
        public TypeIdentity First { get; } = first.Identity;
        public int Complexity { get; set; }
        public int SourceLines { get; set; }
        public int ExecutableLines { get; set; }
        public HashSet<INamedTypeSymbol> Coupling { get; } = new(SymbolEqualityComparer.Default);
        public List<MemberMeasure> Members { get; } = [];
    }
}
