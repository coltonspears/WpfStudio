using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Formatting;
using WpfStudio.Contracts;
using Kinds = WpfStudio.Contracts.MemberRefactoringKinds;
using Options = WpfStudio.Contracts.MemberRefactoringOptions;

namespace WpfStudio.Workspace;

/// <summary>Generate constructor, Equals and GetHashCode, and overrides.</summary>
public static partial class CSharpMemberRefactorings
{
    // ------------------------------------------------------------------ Generate constructor

    private static bool HasPrimaryConstructor(INamedTypeSymbol type) =>
        type.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is TypeDeclarationSyntax { ParameterList: not null });

    /// <summary>Instance fields and the properties a constructor can assign: those with a setter, and get-only auto-properties.</summary>
    private static IEnumerable<ISymbol> ConstructorCandidates(INamedTypeSymbol type) => SourceMembers(type).Where(member => member switch
    {
        IFieldSymbol field => !field.IsStatic && !field.IsConst && field.CanBeReferencedByName,
        IPropertySymbol property => !property.IsStatic && !property.IsIndexer && !property.IsAbstract && property.CanBeReferencedByName && property.ExplicitInterfaceImplementations.IsEmpty
            && (property.SetMethod is not null || IsAutoProperty(property)),
        _ => false
    });

    private static MemberRefactoringOffer? ConstructorOffer(Site site)
    {
        var type = site.Type;
        // A primary constructor must be called by every other one; what to pass it is a choice this form does not ask for.
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || type.IsStatic || HasPrimaryConstructor(type)) return null;
        var candidates = ConstructorCandidates(type).ToArray();
        if (candidates.Length == 0) return null;
        return new(Kinds.Constructor, "Generate constructor…", type.Name, [.. candidates.Select(candidate => Choice(candidate, !HasInitializer(candidate)))],
            [new(Options.NullChecks, "Throw for null arguments", false, "Each parameter of a reference type that is not nullable is checked with ArgumentNullException")],
            Note: "Members with an initializer start unticked.");
    }

    private static ITypeSymbol MemberType(ISymbol member) => member switch
    {
        IFieldSymbol field => field.Type,
        IPropertySymbol property => property.Type,
        IEventSymbol @event => @event.Type,
        IMethodSymbol method => method.ReturnType,
        _ => throw new ArgumentOutOfRangeException(nameof(member))
    };

    /// <summary>A camel-case parameter name for a member: <c>_count</c>, <c>m_count</c> and <c>Count</c> all become <c>count</c>.</summary>
    internal static string ParameterName(string member)
    {
        var name = member.StartsWith("m_", StringComparison.Ordinal) ? member[2..] : member;
        name = name.TrimStart('_');
        return name.Length == 0 ? "value" : char.ToLowerInvariant(name[0]) + name[1..];
    }

    private static bool NeedsNullCheck(ITypeSymbol type) => type.IsReferenceType && type.NullableAnnotation != NullableAnnotation.Annotated;

    private static async Task<MemberRefactoringEdit> GenerateConstructorAsync(Site site, IReadOnlyList<string> ids, bool nullChecks, CancellationToken token)
    {
        var type = site.Type;
        if (ConstructorOffer(site) is null) throw new InvalidOperationException($"A constructor cannot be generated for {type.Name} here.");
        var chosen = Chosen(ConstructorCandidates(type), ids);
        var types = chosen.Select(MemberType).ToArray();
        if (type.InstanceConstructors.Any(constructor => !constructor.IsImplicitlyDeclared && constructor.Parameters.Select(parameter => parameter.Type).SequenceEqual(types, SymbolEqualityComparer.Default)))
            throw new InvalidOperationException($"{type.Name} already has a constructor that takes ({string.Join(", ", types.Select(t => t.ToDisplayString(ShortFormat)))}). Choose other members.");
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var parameters = chosen.Select(member =>
        {
            var name = Unique(ParameterName(member.Name), taken);
            taken.Add(name);
            return name;
        }).ToArray();
        var throwIfNull = nullChecks && site.Model.Compilation.GetTypeByMetadataName("System.ArgumentNullException")?.GetMembers("ThrowIfNull").Length > 0;
        var newline = NewLine(site.Root);
        var text = new StringBuilder();
        text.Append(type.IsAbstract ? "protected " : "public ").Append(Escape(type.Name)).Append('(')
            .AppendJoin(", ", chosen.Select((member, i) => TypeText(types[i]) + " " + Escape(parameters[i]))).Append(')').Append(newline).Append('{').Append(newline);
        for (var i = 0; i < chosen.Count; i++)
            if (throwIfNull && NeedsNullCheck(types[i])) text.Append($"global::System.ArgumentNullException.ThrowIfNull({Escape(parameters[i])});").Append(newline);
        for (var i = 0; i < chosen.Count; i++)
        {
            var member = Escape(chosen[i].Name);
            var target = taken.Contains(chosen[i].Name) ? "this." + member : member;
            var value = Escape(parameters[i]);
            if (nullChecks && !throwIfNull && NeedsNullCheck(types[i])) value += $" ?? throw new global::System.ArgumentNullException(nameof({value}))";
            text.Append($"{target} = {value};").Append(newline);
        }
        text.Append('}').Append(newline);
        // After the last constructor, else after the fields and properties, as Visual Studio places it.
        var members = site.Declaration.Members;
        var index = members.LastIndexOf(member => member is ConstructorDeclarationSyntax) + 1;
        if (index == 0) index = members.LastIndexOf(member => member is BaseFieldDeclarationSyntax or PropertyDeclarationSyntax) + 1;
        var constructor = ParseMember(text.ToString()).WithLeadingTrivia(index > 0 ? SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(newline)) : default);
        var document = site.Document.WithSyntaxRoot(site.Root.ReplaceNode(site.Declaration, InsertMembers(site.Declaration, index, [constructor])));
        document = await TidyAsync(document, token).ConfigureAwait(false);
        return new($"Generate constructor {type.Name}({string.Join(", ", types.Select(t => t.ToDisplayString(ShortFormat)))})", document.Project.Solution, []);
    }

    // ------------------------------------------------------------------ Generate Equals and GetHashCode

    private static IEnumerable<ISymbol> EqualityCandidates(INamedTypeSymbol type) => SourceMembers(type).Where(member => member switch
    {
        IFieldSymbol field => !field.IsStatic && !field.IsConst && field.CanBeReferencedByName,
        IPropertySymbol property => !property.IsStatic && !property.IsIndexer && property.GetMethod is not null && property.CanBeReferencedByName && property.ExplicitInterfaceImplementations.IsEmpty,
        _ => false
    });

    private static bool DeclaresOverride(INamedTypeSymbol type, string name, int parameters) =>
        type.GetMembers(name).OfType<IMethodSymbol>().Any(method => method.IsOverride && !method.IsImplicitlyDeclared && method.Parameters.Length == parameters);

    /// <summary>A base class between the type and object overrides the method, so the generated one combines the base's answer.</summary>
    private static bool BaseOverrides(INamedTypeSymbol type, string name, int parameters)
    {
        for (var current = type.BaseType; current is not null && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType); current = current.BaseType)
            if (current.GetMembers(name).OfType<IMethodSymbol>().Any(method => method.IsOverride && method.Parameters.Length == parameters)) return true;
        return false;
    }

    private static bool DeclaresTypedEquals(INamedTypeSymbol type) => type.GetMembers("Equals").OfType<IMethodSymbol>()
        .Any(method => !method.IsStatic && method.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type));

    private static bool ImplementsEquatable(INamedTypeSymbol type) => type.AllInterfaces.Any(@interface =>
        @interface.OriginalDefinition.ToDisplayString() == "System.IEquatable<T>" && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[0], type));

    private static bool DeclaresEqualityOperator(INamedTypeSymbol type) =>
        type.GetMembers(WellKnownMemberNames.EqualityOperatorName).Any() || type.GetMembers(WellKnownMemberNames.InequalityOperatorName).Any();

    private static MemberRefactoringOffer? EqualityOffer(Site site)
    {
        var type = site.Type;
        // A record has value equality already; one that already overrides either method is left to be edited by hand. So is one with
        // its own typed Equals: which members that compares is unknown, and a hash of the chosen members could disagree with it.
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || type.IsRecord || type.IsStatic
            || DeclaresOverride(type, nameof(Equals), 1) || DeclaresOverride(type, nameof(GetHashCode), 0)
            || DeclaresTypedEquals(type) || ImplementsEquatable(type)) return null;
        var candidates = EqualityCandidates(type).ToArray();
        if (candidates.Length == 0) return null;
        List<MemberOption> options = [new(Options.Equatable, $"Implement IEquatable<{type.Name}>", true, "A typed Equals that avoids boxing and casts; Equals(object) calls it")];
        if (!DeclaresEqualityOperator(type))
            options.Add(new(Options.Operators, "Generate operators == and !=", false, "Operators that compare as Equals does"));
        return new(Kinds.Equality, "Generate Equals and GetHashCode…", type.Name,
            [.. candidates.Select(candidate => Choice(candidate, candidate is IFieldSymbol || candidate is IPropertySymbol property && IsAutoProperty(property)))], options,
            Note: "Fields and auto-properties start ticked; computed properties usually repeat them.");
    }

    /// <summary>
    /// Types whose == means what Equals means: integers, decimal, bool, char, string, enums and nullable forms of them. Not float and
    /// double: NaN == NaN is false, so an object holding NaN would not equal itself; their Equals says true, as their hash codes agree.
    /// </summary>
    private static bool ComparesWithOperator(ITypeSymbol type)
    {
        if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T && type is INamedTypeSymbol { TypeArguments: [var inner] }) type = inner;
        return type.TypeKind == TypeKind.Enum || type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_SByte or SpecialType.System_Byte
            or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
            or SpecialType.System_Decimal or SpecialType.System_String or SpecialType.System_IntPtr or SpecialType.System_UIntPtr;
    }

    private static async Task<MemberRefactoringEdit> GenerateEqualityAsync(Site site, IReadOnlyList<string> ids, bool equatable, bool operators, CancellationToken token)
    {
        var type = site.Type;
        if (EqualityOffer(site) is not { } offer) throw new InvalidOperationException($"Equals and GetHashCode cannot be generated for {type.Name} here.");
        var chosen = Chosen(EqualityCandidates(type), ids);
        operators &= offer.Options.Any(option => option.Id == Options.Operators);
        var isClass = type.TypeKind == TypeKind.Class;
        var annotate = Annotates(site);
        string self = TypeText(type), nullableSelf = isClass && annotate ? self + "?" : self, objectType = annotate ? "object?" : "object";
        var names = type.MemberNames.ToHashSet(StringComparer.Ordinal);
        string obj = Unique("obj", names), other = Unique("other", names);
        var baseEquals = isClass && BaseOverrides(type, nameof(Equals), 1);
        var baseHash = isClass && BaseOverrides(type, nameof(GetHashCode), 0);
        var newline = NewLine(site.Root);

        string Comparisons(string against) => string.Join(" && ", chosen.Select(member =>
        {
            var name = Escape(member.Name);
            var memberType = MemberType(member);
            return ComparesWithOperator(memberType) ? $"{name} == {against}.{name}"
                : $"global::System.Collections.Generic.EqualityComparer<{TypeText(memberType)}>.Default.Equals({name}, {against}.{name})";
        }));

        var generated = new List<MemberDeclarationSyntax>();
        if (equatable)
        {
            generated.Add(ParseMember(isClass
                ? $"public override bool Equals({objectType} {obj}) => Equals({obj} as {self});"
                : $"public override bool Equals({objectType} {obj}) => {obj} is {self} {other} && Equals({other});"));
            generated.Add(ParseMember(isClass
                ? $"public bool Equals({nullableSelf} {other}) => {other} is not null{(baseEquals ? $" && base.Equals({other})" : "")} && {Comparisons(other)};"
                : $"public bool Equals({self} {other}) => {Comparisons(other)};"));
        }
        else generated.Add(ParseMember($"public override bool Equals({objectType} {obj}) => {obj} is {self} {other}{(baseEquals ? $" && base.Equals({obj})" : "")} && {Comparisons(other)};"));

        var hashed = (baseHash ? ["base.GetHashCode()"] : Array.Empty<string>()).Concat(chosen.Select(member => Escape(member.Name))).ToArray();
        if (site.Model.Compilation.GetTypeByMetadataName("System.HashCode") is not null)
        {
            if (hashed.Length <= 8) generated.Add(ParseMember($"public override int GetHashCode() => global::System.HashCode.Combine({string.Join(", ", hashed)});"));
            else
            {
                var hash = Unique("hash", names);
                generated.Add(ParseMember($"public override int GetHashCode(){newline}{{{newline}var {hash} = new global::System.HashCode();{newline}"
                    + string.Concat(hashed.Select(value => $"{hash}.Add({value});{newline}")) + $"return {hash}.ToHashCode();{newline}}}"));
            }
        }
        else
        {
            // Before .NET Core 2.1 and .NET Standard 2.1 there is no HashCode; this is the combination Visual Studio wrote then.
            var hash = Unique("hash", names);
            var parts = (baseHash ? ["base.GetHashCode()"] : Array.Empty<string>())
                .Concat(chosen.Select(member => $"global::System.Collections.Generic.EqualityComparer<{TypeText(MemberType(member))}>.Default.GetHashCode({Escape(member.Name)})"));
            generated.Add(ParseMember($"public override int GetHashCode(){newline}{{{newline}unchecked{newline}{{{newline}var {hash} = 17;{newline}"
                + string.Concat(parts.Select(part => $"{hash} = {hash} * 23 + {part};{newline}")) + $"return {hash};{newline}}}{newline}}}"));
        }
        if (operators)
        {
            string left = Unique("left", names), right = Unique("right", names);
            generated.Add(ParseMember(isClass
                ? $"public static bool operator ==({nullableSelf} {left}, {nullableSelf} {right}) => global::System.Collections.Generic.EqualityComparer<{nullableSelf}>.Default.Equals({left}, {right});"
                : $"public static bool operator ==({self} {left}, {self} {right}) => {left}.Equals({right});"));
            generated.Add(ParseMember($"public static bool operator !=({nullableSelf} {left}, {nullableSelf} {right}) => !({left} == {right});"));
        }

        var declaration = InsertMembers(site.Declaration, site.Declaration.Members.Count, generated.Select(member => member.WithLeadingTrivia(SyntaxFactory.EndOfLine(newline))));
        if (equatable)
        {
            var generator = SyntaxGenerator.GetGenerator(site.Document);
            var withInterface = (TypeDeclarationSyntax)generator.AddInterfaceType(declaration, Generated(SyntaxFactory.ParseTypeName($"global::System.IEquatable<{self}>")));
            declaration = withInterface.BaseList is { } list ? withInterface.WithBaseList(list.WithAdditionalAnnotations(Formatter.Annotation)) : withInterface;
        }
        var document = await TidyAsync(site.Document.WithSyntaxRoot(site.Root.ReplaceNode(site.Declaration, declaration)), token).ConfigureAwait(false);
        return new("Generate Equals and GetHashCode for " + type.Name, document.Project.Solution, []);
    }

    // ------------------------------------------------------------------ Generate overrides

    private static ISymbol? Overridden(ISymbol member) => member switch
    {
        IMethodSymbol method => method.OverriddenMethod,
        IPropertySymbol property => property.OverriddenProperty,
        IEventSymbol @event => @event.OverriddenEvent,
        _ => null
    };

    /// <summary>The base members this type can still override, nearest base first; each overridden member appears once, as its latest override.</summary>
    private static IReadOnlyList<ISymbol> OverrideCandidates(INamedTypeSymbol type, Compilation compilation)
    {
        var covered = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var member in type.GetMembers()) Cover(member);
        var candidates = new List<ISymbol>();
        for (var current = type.BaseType; current is not null; current = current.BaseType)
            foreach (var member in current.GetMembers())
            {
                if (!covered.Contains(member) && member is { IsStatic: false, IsSealed: false } && (member.IsVirtual || member.IsAbstract || member.IsOverride)
                    && member is IMethodSymbol { MethodKind: MethodKind.Ordinary, ReturnsByRef: false, ReturnsByRefReadonly: false } or IPropertySymbol { ReturnsByRef: false, ReturnsByRefReadonly: false }
                    && member.CanBeReferencedByName | member is IPropertySymbol { IsIndexer: true }
                    && compilation.IsSymbolAccessibleWithin(member, type))
                    candidates.Add(member);
                Cover(member);
            }
        return candidates;

        void Cover(ISymbol member)
        {
            for (var overridden = Overridden(member); overridden is not null; overridden = Overridden(overridden)) covered.Add(overridden);
        }
    }

    private static MemberRefactoringOffer? OverridesOffer(Site site)
    {
        var type = site.Type;
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || type.IsStatic) return null;
        var candidates = OverrideCandidates(type, site.Model.Compilation);
        if (candidates.Count == 0) return null;
        return new(Kinds.Overrides, "Generate overrides…", type.Name,
            [.. candidates.Select(candidate => Choice(candidate, candidate.IsAbstract) with { Display = candidate.ToDisplayString(ShortFormat) + "  (" + candidate.ContainingType.Name + ")" })], [],
            Note: "Abstract members start ticked. The others call the base implementation until you change them.");
    }

    private static Accessibility OverrideAccessibility(ISymbol member, Compilation compilation) =>
        member.DeclaredAccessibility == Accessibility.ProtectedOrInternal && !SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, compilation.Assembly)
            ? Accessibility.Protected : member.DeclaredAccessibility;

    private static async Task<MemberRefactoringEdit> GenerateOverridesAsync(Site site, IReadOnlyList<string> ids, CancellationToken token)
    {
        var type = site.Type;
        var compilation = site.Model.Compilation;
        if (OverridesOffer(site) is null) throw new InvalidOperationException($"{type.Name} has nothing left to override.");
        var chosen = Chosen(OverrideCandidates(type, compilation), ids);
        var generator = SyntaxGenerator.GetGenerator(site.Document);
        var newline = NewLine(site.Root);
        var generated = chosen.Select(member => (MemberDeclarationSyntax)Generated(Override(generator, member, type, compilation)).WithLeadingTrivia(SyntaxFactory.EndOfLine(newline))).ToArray();
        var declaration = InsertMembers(site.Declaration, site.Declaration.Members.Count, generated);
        var document = await TidyAsync(site.Document.WithSyntaxRoot(site.Root.ReplaceNode(site.Declaration, declaration)), token).ConfigureAwait(false);
        return new(chosen.Count == 1 ? $"Override {chosen[0].Name}" : $"Generate {chosen.Count} overrides", document.Project.Solution, []);
    }

    private static SyntaxNode Override(SyntaxGenerator generator, ISymbol member, INamedTypeSymbol type, Compilation compilation)
    {
        const string NotImplemented = "throw new global::System.NotImplementedException();";
        var accessibility = OverrideAccessibility(member, compilation);
        StatementSyntax Statement(string text) => SyntaxFactory.ParseStatement(text);
        switch (member)
        {
            case IMethodSymbol method:
            {
                var typeArguments = method.TypeParameters.Length == 0 ? "" : "<" + string.Join(", ", method.TypeParameters.Select(parameter => Escape(parameter.Name))) + ">";
                var call = $"base.{Escape(method.Name)}{typeArguments}({Arguments(method.Parameters)})";
                var body = Statement(method.IsAbstract ? NotImplemented : method.ReturnsVoid ? call + ";" : "return " + call + ";");
                var declaration = (MethodDeclarationSyntax)generator.MethodDeclaration(method, [body]);
                // An override inherits its constraints. It may only say class, struct or default, which T? needs to mean the right thing.
                declaration = declaration.WithConstraintClauses(SyntaxFactory.List(method.TypeParameters.Select(OverrideConstraint).OfType<TypeParameterConstraintClauseSyntax>()));
                // The generator leaves the body out of a method whose symbol is abstract.
                if (declaration.Body is null && declaration.ExpressionBody is null) declaration = declaration.WithBody(SyntaxFactory.Block(body)).WithSemicolonToken(default);
                return generator.WithAccessibility(generator.WithModifiers(declaration, DeclarationModifiers.Override), accessibility);
            }
            case IPropertySymbol property:
            {
                var canGet = property.GetMethod is { } getter && compilation.IsSymbolAccessibleWithin(getter, type);
                var canSet = property.SetMethod is { } setter && compilation.IsSymbolAccessibleWithin(setter, type);
                var access = property.IsIndexer ? $"base[{Arguments(property.Parameters)}]" : "base." + Escape(property.Name);
                var get = property.IsAbstract ? NotImplemented : $"return {access};";
                var set = property.IsAbstract ? NotImplemented : $"{access} = value;";
                var modifiers = DeclarationModifiers.Override.WithIsReadOnly(!canSet).WithIsWriteOnly(!canGet);
                var declaration = property.IsIndexer
                    ? generator.IndexerDeclaration(property.Parameters.Select(parameter => generator.ParameterDeclaration(parameter)), generator.TypeExpression(property.Type), accessibility, modifiers,
                        canGet ? [Statement(get)] : null, canSet ? [Statement(set)] : null)
                    : generator.PropertyDeclaration(Escape(property.Name), generator.TypeExpression(property.Type), accessibility, modifiers, canGet ? [Statement(get)] : null, canSet ? [Statement(set)] : null);
                // A setter less visible than the property keeps its own accessibility; an init-only one stays init-only.
                if (canSet && property.SetMethod is { } setMethod && declaration is BasePropertyDeclarationSyntax { AccessorList: { } accessors }
                    && accessors.Accessors.FirstOrDefault(accessor => accessor.IsKind(SyntaxKind.SetAccessorDeclaration)) is { } setAccessor)
                {
                    var replaced = setMethod.IsInitOnly
                        ? SyntaxFactory.AccessorDeclaration(SyntaxKind.InitAccessorDeclaration).WithAttributeLists(setAccessor.AttributeLists).WithModifiers(setAccessor.Modifiers)
                            .WithBody(setAccessor.Body).WithExpressionBody(setAccessor.ExpressionBody).WithSemicolonToken(setAccessor.SemicolonToken)
                        : setAccessor;
                    var setAccessibility = OverrideAccessibility(setMethod, compilation);
                    if (setAccessibility != accessibility) replaced = (AccessorDeclarationSyntax)generator.WithAccessibility(replaced, setAccessibility);
                    declaration = declaration.ReplaceNode(setAccessor, replaced);
                }
                return declaration;
            }
            default:
                throw new InvalidOperationException($"{member.Name} cannot be overridden here.");
        }
    }

    private static TypeParameterConstraintClauseSyntax? OverrideConstraint(ITypeParameterSymbol parameter)
    {
        TypeParameterConstraintSyntax? constraint = parameter.HasReferenceTypeConstraint ? SyntaxFactory.ClassOrStructConstraint(SyntaxKind.ClassConstraint)
            : parameter.HasValueTypeConstraint ? SyntaxFactory.ClassOrStructConstraint(SyntaxKind.StructConstraint)
            : UsesNullable() ? SyntaxFactory.DefaultConstraint() : null;
        return constraint is null ? null : SyntaxFactory.TypeParameterConstraintClause(SyntaxFactory.IdentifierName(parameter.Name), SyntaxFactory.SingletonSeparatedList(constraint));

        bool UsesNullable() => parameter.DeclaringMethod is { } method && method.Parameters.Select(p => p.Type).Append(method.ReturnType).Any(Mentions);

        bool Mentions(ITypeSymbol type) => type switch
        {
            ITypeParameterSymbol other => SymbolEqualityComparer.Default.Equals(other, parameter) && other.NullableAnnotation == NullableAnnotation.Annotated,
            INamedTypeSymbol named => named.TypeArguments.Any(Mentions),
            IArrayTypeSymbol array => Mentions(array.ElementType),
            _ => false
        };
    }

    private static string Arguments(IEnumerable<IParameterSymbol> parameters) => string.Join(", ", parameters.Select(parameter => parameter.RefKind switch
    {
        RefKind.Ref => "ref ",
        RefKind.Out => "out ",
        RefKind.In or RefKind.RefReadOnlyParameter => "in ",
        _ => ""
    } + Escape(parameter.Name)));
}
