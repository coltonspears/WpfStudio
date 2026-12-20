using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Postfix templates: after <c>customers.</c> the completion list also offers <c>foreach</c>, which turns what was typed into
/// <c>foreach (var customer in customers)</c>. Which ones are offered follows from the expression's type, and from whether a
/// statement can stand where it does.
/// </summary>
internal static class PostfixExpressions
{
    // As for the origins: the list is ready, and these must not hold it back while a compilation is being made.
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(250);

    public static async Task<PostfixTemplates?> FindAsync(Document document, int start, int caret, CancellationToken cancellationToken)
    {
        try
        {
            return await LookUpAsync(document, start, caret, cancellationToken).WaitAsync(Budget, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    internal static async Task<PostfixTemplates?> LookUpAsync(Document document, int start, int caret, CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (model is null) return null;
        var root = await model.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        if (CompletionOrigins.Receiver(root, start) is not { } receiver || receiver.ContainsDirectives || !CanMove(receiver)) return null;
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var items = Templates(new Subject(model, receiver, text, caret, cancellationToken)).ToArray();
        return items.Length == 0 ? null : new(receiver.SpanStart, items);
    }

    // Inside a?.b the expression before the dot is only a part of one. Names of namespaces, usings and attributes are no expressions at all.
    private static bool CanMove(ExpressionSyntax receiver)
    {
        foreach (var node in receiver.Ancestors())
            switch (node)
            {
                case ConditionalAccessExpressionSyntax access when access.Span.Contains(receiver.Span) && !access.Expression.Span.Contains(receiver.Span):
                    return false;
                case UsingDirectiveSyntax or AttributeSyntax or CrefSyntax:
                    return false;
                case BaseNamespaceDeclarationSyntax ns when ns.Name.Span.Contains(receiver.Span):
                    return false;
            }
        return true;
    }

    private static IEnumerable<PostfixTemplate> Templates(Subject at)
    {
        string e = at.Expression, shown = at.Shown;
        if (at.NamedType is { } named)
        {
            if (named is { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false, IsStatic: false }) yield return new("new", $"new {shown}()", $"new {e}($end$)");
            if (!at.StartsStatement) yield return new("typeof", $"typeof({shown})", $"typeof({e})$end$");
            if (!at.StartsStatement) yield return new("nameof", $"nameof({shown})", $"nameof({e})$end$");
            yield break;
        }
        if (at.Type is not { } type) yield break;

        // A statement and the block that follows it.
        static PostfixTemplate Block(string name, string shownHead, string head) => new(name, shownHead, head + "\n{\n    $end$\n}");
        if (at.TakesBlock)
        {
            if (at.IsBoolean)
            {
                yield return Block("if", $"if ({shown})", $"if ({e})");
                yield return Block("else", $"if (!{shown})", $"if (!{e})");
                yield return Block("while", $"while ({shown})", $"while ({e})");
            }
            if (at.CanBeNull)
            {
                yield return Block("null", $"if ({shown} is null)", $"if ({e} is null)");
                yield return Block("notnull", $"if ({shown} is not null)", $"if ({e} is not null)");
            }
            if (at.Loop is { } loop) yield return Block("foreach", $"{loop} (var {at.ItemName} in {shown})", $"{loop} (var $item={at.ItemName}$ in {e})");
            if (at.Count is { } count)
            {
                yield return Block("for", $"for (int i = 0; i < {shown}{count}; i++)", $"for (int $i=i$ = 0; $i$ < {e}{count}; $i$++)");
                // Backwards over a number counts it down to one; over a list it starts at the last index.
                var (from, until) = count.Length == 0 ? ("", "> 0") : (count + " - 1", ">= 0");
                yield return Block("forr", $"for (int i = {shown}{from}; i {until}; i--)", $"for (int $i=i$ = {e}{from}; $i$ {until}; $i$--)");
            }
            if (at.IsLock) yield return Block("lock", $"lock ({shown})", $"lock ({e})");
            if (at.IsSwitchable) yield return Block("switch", $"switch ({shown})", $"switch ({e})");
        }
        string end = at.HasSemicolon ? "" : ";";
        if (at.StartsStatement)
        {
            if (at.Returns) yield return new("return", $"return {shown};", $"return {e}{end}$end$");
            if (at.IsException) yield return new("throw", $"throw {shown};", $"throw {e}{end}$end$");
            if (at.UsingKeyword is { } keyword) yield return new("using", $"{keyword} var {at.VariableName} = {shown};", $"{keyword} var $name={at.VariableName}$ = {e}{end}$end$");
            if (!at.IsVariable) yield return new("var", $"var {at.VariableName} = {shown};", $"var $name={at.VariableName}$ = {e}{end}$end$");
        }
        if (at.IsAwaitable) yield return new("await", $"await {shown}", at.StartsStatement ? $"await {e}{end}$end$" : $"await {e}$end$");
        if (at.IsBoolean && !at.StartsStatement) yield return new("not", $"!{shown}", $"!{e}$end$");
        yield return new("cast", $"((Type){shown})", $"(($type={CastTarget(type)}$){e})$end$");
        if (at.IsName && !at.StartsStatement) yield return new("nameof", $"nameof({shown})", $"nameof({e})$end$");
    }

    // An int is cast to a double far more often than to anything else; for the rest there is nothing to go by.
    private static string CastTarget(ITypeSymbol type) => type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 ? "double" : type.SpecialType is SpecialType.System_Double or SpecialType.System_Single ? "int" : "Type";

    /// <summary>The expression before the dot, and what its type and place say about it.</summary>
    private sealed class Subject
    {
        private readonly SemanticModel _model;
        private readonly ExpressionSyntax _receiver;
        private readonly int _position;
        private readonly ISymbol? _symbol;
        private readonly IMethodSymbol? _method;

        public Subject(SemanticModel model, ExpressionSyntax receiver, SourceText text, int caret, CancellationToken token)
        {
            _model = model;
            _receiver = receiver;
            _position = receiver.SpanStart;
            // "order." with a declaration on the next line parses as the start of a type name, so it is bound again as the expression it is.
            if (receiver.Parent is QualifiedNameSyntax)
            {
                var expression = SyntaxFactory.ParseExpression(receiver.ToString());
                _symbol = model.GetSpeculativeSymbolInfo(_position, expression, SpeculativeBindingOption.BindAsExpression).Symbol;
                Type = model.GetSpeculativeTypeInfo(_position, expression, SpeculativeBindingOption.BindAsExpression).Type;
            }
            else
            {
                _symbol = model.GetSymbolInfo(receiver, token).Symbol;
                Type = model.GetTypeInfo(receiver, token).Type;
            }
            NamedType = _symbol as INamedTypeSymbol;
            if (_symbol is INamespaceOrTypeSymbol || Type is IErrorTypeSymbol or { SpecialType: SpecialType.System_Void }) Type = null;
            _method = model.GetEnclosingSymbol(_position, token) as IMethodSymbol;

            var line = text.Lines.GetLineFromPosition(_position);
            var indent = text.ToString(TextSpan.FromBounds(line.Start, _position)) is var before && string.IsNullOrWhiteSpace(before) ? before : "";
            // The snippet is indented where it goes in, so the lines of a longer expression give up the indentation they have.
            var lines = receiver.ToString().ReplaceLineEndings("\n").Split('\n').Select((part, i) => i > 0 && part.StartsWith(indent, StringComparison.Ordinal) ? part[indent.Length..] : part).ToArray();
            Expression = string.Join('\n', lines).Replace("$", "$$");
            var single = string.Concat(lines.Select(part => part.Trim()));
            Shown = single.Length <= 40 ? single : single[..24] + "…" + single[^14..];

            var rest = text.ToString(TextSpan.FromBounds(caret, text.Lines.GetLineFromPosition(caret).End)).Trim();
            HasSemicolon = rest.StartsWith(';');
            StartsStatement = rest is "" or ";" && receiver.FirstAncestorOrSelf<StatementSyntax>() is ExpressionStatementSyntax or LocalDeclarationStatementSyntax
                && receiver.FirstAncestorOrSelf<StatementSyntax>()!.SpanStart == _position;
        }

        /// <summary>The expression as a snippet body writes it, and as the list shows it.</summary>
        public string Expression { get; }
        public string Shown { get; }
        /// <summary>Set when the name is a type's, as in <c>StringBuilder.</c></summary>
        public INamedTypeSymbol? NamedType { get; }
        public ITypeSymbol? Type { get; }

        /// <summary>Nothing stands before the expression in its statement, nor after the caret on its line.</summary>
        public bool StartsStatement { get; }
        public bool HasSemicolon { get; }
        public bool TakesBlock => StartsStatement && !HasSemicolon;

        public bool IsBoolean => Type!.SpecialType == SpecialType.System_Boolean;

        public bool CanBeNull => _receiver is not (ThisExpressionSyntax or BaseExpressionSyntax or LiteralExpressionSyntax or BaseObjectCreationExpressionSyntax)
            && (Type!.IsReferenceType || Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T || Type is ITypeParameterSymbol { HasValueTypeConstraint: false });

        public bool IsException => Inherits("System.Exception");
        public bool IsLock => Type!.SpecialType == SpecialType.System_Object || FullName(Type) == "System.Threading.Lock";
        public bool IsSwitchable => Type!.TypeKind == TypeKind.Enum || Type.SpecialType is SpecialType.System_String or SpecialType.System_Char || IsInteger;
        public bool IsName => _symbol is ILocalSymbol or IParameterSymbol or IFieldSymbol or IPropertySymbol or IEventSymbol && _receiver is SimpleNameSyntax or MemberAccessExpressionSyntax;
        public bool IsVariable => _symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol || _receiver is ThisExpressionSyntax or BaseExpressionSyntax;
        public bool IsAwaitable => CanAwait && HasMember<IMethodSymbol>("GetAwaiter", method => method.Parameters.IsEmpty);
        private bool IsInteger => Type!.SpecialType is >= SpecialType.System_SByte and <= SpecialType.System_UInt64;
        // Statements at the top of a file have no method to mark async; the compiler does it for them.
        private bool CanAwait => _method is null or { IsAsync: true } || _receiver.FirstAncestorOrSelf<GlobalStatementSyntax>() is not null && _method.MethodKind == MethodKind.Ordinary;

        public string? Loop => Type is IArrayTypeSymbol || Implements("System.Collections.IEnumerable") || HasMember<IMethodSymbol>("GetEnumerator", method => method.Parameters.IsEmpty) ? "foreach"
            : CanAwait && Implements("System.Collections.Generic.IAsyncEnumerable") ? "await foreach" : null;

        /// <summary>What to write after the expression for its number of elements: nothing for a number itself, null when it cannot be counted by index.</summary>
        public string? Count => IsInteger ? "" : Type is IArrayTypeSymbol { Rank: 1 } ? ".Length"
            : !HasMember<IPropertySymbol>("this[]", property => property.Parameters is [{ Type.SpecialType: SpecialType.System_Int32 }]) ? null
            : new[] { "Count", "Length" }.Where(name => HasMember<IPropertySymbol>(name, property => property.Type.SpecialType == SpecialType.System_Int32)).Select(name => "." + name).FirstOrDefault();

        // A variable that already holds something disposable is disposed by whoever made it. A task is disposable too, but never meant to be.
        public string? UsingKeyword => IsName || IsVariable || Inherits("System.Threading.Tasks.Task") ? null
            : Implements("System.IDisposable") ? "using" : CanAwait && Implements("System.IAsyncDisposable") ? "await using" : null;

        public bool Returns
        {
            get
            {
                // What a lambda returns is worked out from what it returns.
                if (_method is null) return false;
                if (_method.MethodKind == MethodKind.AnonymousFunction) return true;
                if (_method.ReturnsVoid) return false;
                var expected = _method.ReturnType;
                if (_method.IsAsync)
                {
                    if (expected is not INamedTypeSymbol { TypeArguments: [var result] }) return false;
                    expected = result;
                }
                return _model.ClassifyConversion(_receiver, expected) is { IsImplicit: true } || _model.Compilation.ClassifyCommonConversion(Type!, expected) is { IsImplicit: true };
            }
        }

        // ------------------------------------------------------------------ Names

        private static readonly string[] Verbs = ["Get", "Create", "Load", "Find", "Read", "Build", "Open", "Fetch", "Make", "Parse", "To", "As"];

        /// <summary>A name for what the expression gives: what the method or member is called, or else its type.</summary>
        public string VariableName => Unused(FromExpression() ?? FromType(Type!) ?? "value");

        /// <summary>A name for one element: the collection's own in the singular, or else the element's type.</summary>
        public string ItemName
        {
            get
            {
                var name = FromExpression();
                if (name is not null && Singular(name) is { } one) return Unused(one);
                var element = Type is IArrayTypeSymbol array ? array.ElementType : Type!.AllInterfaces.Prepend(Type as INamedTypeSymbol)
                    .FirstOrDefault(type => type is { TypeArguments.Length: 1 } && type.ConstructedFrom.ToDisplayString() is "System.Collections.Generic.IEnumerable<T>" or "System.Collections.Generic.IAsyncEnumerable<T>")?.TypeArguments[0];
                return Unused((element is null ? null : FromType(element)) ?? "item");
            }
        }

        private string? FromExpression()
        {
            var name = _receiver switch
            {
                InvocationExpressionSyntax { Expression: var called } => Name(called),
                BaseObjectCreationExpressionSyntax or LiteralExpressionSyntax or ElementAccessExpressionSyntax => null,
                _ => Name(_receiver)
            };
            if (name is null) return null;
            if (_receiver is InvocationExpressionSyntax)
            {
                if (name.EndsWith("Async", StringComparison.Ordinal)) name = name[..^5];
                var verb = Verbs.FirstOrDefault(verb => name.StartsWith(verb, StringComparison.Ordinal) && (name.Length == verb.Length || char.IsUpper(name[verb.Length])));
                // A method that is only a verb, or none of these, says what it does and not what comes out.
                if (verb is null || name.Length == verb.Length) return null;
                name = name[verb.Length..];
                // File.OpenRead gives a stream, not a "read".
                if (Verbs.Contains(name)) return null;
            }
            return Camel(name);
        }

        private static string? Name(ExpressionSyntax expression) => expression switch
        {
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            _ => null
        };

        private static string? FromType(ITypeSymbol type) => type.SpecialType switch
        {
            SpecialType.System_String => "text", SpecialType.System_Char => "character", SpecialType.System_Object => null,
            not SpecialType.None when type.IsValueType => null,
            _ => type.Name is { Length: > 1 } name && !type.IsTupleType ? Camel(type.TypeKind == TypeKind.Interface && name[0] == 'I' && char.IsUpper(name[1]) ? name[1..] : name) : null
        };

        private static string? Camel(string name)
        {
            name = name.TrimStart('_');
            return name.Length == 0 || !SyntaxFacts.IsValidIdentifier(name) ? null : char.ToLowerInvariant(name[0]) + name[1..];
        }

        private static string? Singular(string name)
        {
            foreach (var suffix in new[] { "List", "Collection", "Array" })
                if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal)) return name[..^suffix.Length];
            if (name.Length < 3 || !name.EndsWith('s') || name.EndsWith("ss", StringComparison.Ordinal)) return null;
            if (name.EndsWith("ies", StringComparison.Ordinal) && name.Length > 4) return name[..^3] + "y";
            return new[] { "sses", "xes", "ches", "shes", "zzes" }.Any(ending => name.EndsWith(ending, StringComparison.Ordinal)) ? name[..^2] : name[..^1];
        }

        private string Unused(string name)
        {
            if (SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None) name = "@" + name;
            // Locals declared further down in the same scope count too: the compiler allows neither to hide the other.
            bool Taken(string candidate) => _model.LookupSymbols(_position, name: candidate.TrimStart('@')).Any(symbol => symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol);
            if (!Taken(name)) return name;
            for (int number = 2; ; number++) if (!Taken(name + number)) return name + number;
        }

        // ------------------------------------------------------------------ Types

        private static string FullName(ITypeSymbol type) => type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + type.Name : type.Name;

        private static IEnumerable<ITypeSymbol> WithBases(ITypeSymbol type)
        {
            for (ITypeSymbol? current = type; current is not null; current = current.BaseType) yield return current;
        }

        private bool Inherits(string name) => WithBases(Type!).Any(type => FullName(type) == name);
        private bool Implements(string name) => Type!.AllInterfaces.Cast<ITypeSymbol>().Append(Type).Any(type => type.TypeKind == TypeKind.Interface && FullName(type) == name);

        private bool HasMember<T>(string name, Func<T, bool> fits) where T : class, ISymbol =>
            WithBases(Type!).Concat(Type!.TypeKind == TypeKind.Interface ? Type.AllInterfaces : []).SelectMany(type => type.GetMembers(name)).OfType<T>()
                .Any(member => !member.IsStatic && member.DeclaredAccessibility == Accessibility.Public && fits(member));
    }
}
