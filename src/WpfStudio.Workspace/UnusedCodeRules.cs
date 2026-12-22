using Microsoft.CodeAnalysis;

namespace WpfStudio.Workspace;

/// <summary>
/// Which declarations Find unused code may report at all. Everything here errs towards keeping: a declaration that the compiler,
/// the runtime or a framework may call without its name appearing in the solution is never reported.
/// </summary>
internal static class UnusedCodeRules
{
    /// <summary>Why a declaration is not checked. <see cref="Kept"/> means something outside the solution's code may use it.</summary>
    internal enum Verdict { Check, Kept, OutOfScope }

    // Attributes that only describe a declaration to people, the debugger or the compiler's flow analysis. Any other attribute may
    // mean a test runner, a serializer, a container, interop or a source generator uses the declaration, so it is kept.
    private static readonly HashSet<string> Descriptive = new(StringComparer.Ordinal)
    {
        "ObsoleteAttribute", "DescriptionAttribute", "DisplayNameAttribute", "CategoryAttribute", "BrowsableAttribute", "EditorBrowsableAttribute",
        "DebuggerDisplayAttribute", "DebuggerBrowsableAttribute", "DebuggerStepThroughAttribute", "DebuggerHiddenAttribute", "PureAttribute",
        "MethodImplAttribute", "SuppressMessageAttribute", "ExcludeFromCodeCoverageAttribute", "FlagsAttribute", "NullableAttribute",
        "NullableContextAttribute", "AllowNullAttribute", "DisallowNullAttribute", "MaybeNullAttribute", "NotNullAttribute", "MaybeNullWhenAttribute",
        "NotNullWhenAttribute", "NotNullIfNotNullAttribute", "MemberNotNullAttribute", "MemberNotNullWhenAttribute", "DoesNotReturnAttribute",
        "DoesNotReturnIfAttribute", "StackTraceHiddenAttribute", "SkipLocalsInitAttribute", "LocalizableAttribute",
    };

    // CommunityToolkit.Mvvm generates a property or command from these; the declaration is used when what it generates is.
    private static readonly HashSet<string> Toolkit = new(StringComparer.Ordinal)
    {
        "ObservablePropertyAttribute", "RelayCommandAttribute", "NotifyPropertyChangedForAttribute", "NotifyCanExecuteChangedForAttribute",
        "NotifyDataErrorInfoAttribute", "NotifyPropertyChangedRecipientsAttribute",
    };

    // The members of a type with one of these are laid out, serialized or seen by COM as declared, whether code names them or not.
    private static readonly HashSet<string> LayoutTypes = new(StringComparer.Ordinal)
    {
        "StructLayoutAttribute", "DataContractAttribute", "SerializableAttribute", "XmlRootAttribute", "XmlTypeAttribute", "ComImportAttribute",
        "ComVisibleAttribute", "InterfaceTypeAttribute", "MessagePackObjectAttribute", "ProtoContractAttribute",
    };

    // Members the compiler calls by their name and shape: foreach, using, await, deconstruction, collection initializers, query
    // expressions, interpolated string handlers, index and range patterns. Also the object members everything inherits, and the
    // ShouldSerialize/Reset pairs designers and serializers look up by name.
    private static readonly HashSet<string> PatternNames = new(StringComparer.Ordinal)
    {
        "Main", "Dispose", "DisposeAsync", "GetEnumerator", "GetAsyncEnumerator", "MoveNext", "MoveNextAsync", "Current", "Deconstruct", "Add",
        "GetAwaiter", "IsCompleted", "GetResult", "OnCompleted", "UnsafeOnCompleted", "ToString", "Equals", "GetHashCode", "Finalize",
        "GetPinnableReference", "Slice", "Length", "Count", "AppendLiteral", "AppendFormatted", "Select", "SelectMany", "Where", "OrderBy",
        "OrderByDescending", "ThenBy", "ThenByDescending", "GroupBy", "Join", "GroupJoin", "Cast", "Create", "PrintMembers", "Clone",
    };

    public static bool IsToolkitAttribute(AttributeData attribute) => attribute.AttributeClass is { } type && Toolkit.Contains(type.Name);

    /// <summary>An attribute that may mean something outside the code uses the declaration.</summary>
    public static bool IsBinding(AttributeData attribute) => attribute.AttributeClass is not { } type
        || !Descriptive.Contains(type.Name) && !Toolkit.Contains(type.Name);

    /// <summary>
    /// Whether to check <paramref name="symbol"/>. <paramref name="checkPublic"/> is whether the user asked for declarations code outside
    /// the assembly can see, in this kind of project; <paramref name="enumMembers"/> whether enum members are checked.
    /// </summary>
    public static Verdict Judge(ISymbol symbol, bool checkPublic, bool enumMembers)
    {
        if (symbol.IsImplicitlyDeclared || symbol.Locations.Any(location => !location.IsInSource)) return Verdict.Kept;
        if (symbol.GetAttributes().Any(IsBinding)) return Verdict.Kept;
        if (symbol.ContainingType is { } owner)
        {
            if (owner.TypeKind == TypeKind.Interface) return Verdict.Kept;
            for (var type = owner; type is not null; type = type.ContainingType)
                if (type.GetAttributes().Any(attribute => attribute.AttributeClass is { } kind && (LayoutTypes.Contains(kind.Name) || kind.Name == "GeneratedCodeAttribute"))) return Verdict.Kept;
        }
        switch (symbol)
        {
            case INamedTypeSymbol type:
                if (type.IsImplicitClass || type.IsScriptClass) return Verdict.Kept;
                if (HasEntryPoint(type) || DerivesFrom(type, "System.Windows.Application")) return Verdict.Kept;
                break;
            case IMethodSymbol method:
                if (method.MethodKind != MethodKind.Ordinary || method.IsOverride || method.IsExtern || method.IsPartialDefinition
                    || method.PartialImplementationPart is not null || method.PartialDefinitionPart is not null || IsWrittenPartial(method)) return Verdict.Kept;
                if (PatternNames.Contains(method.Name) || IsDesignerPair(method)) return Verdict.Kept;
                if (IsImplementation(method)) return Verdict.Kept;
                break;
            case IPropertySymbol property:
                if (property.IsIndexer || property.IsOverride || property.IsExtern || PatternNames.Contains(property.Name) || IsImplementation(property)) return Verdict.Kept;
                if (property.ContainingType is { IsRecord: true } && property.Name == "EqualityContract") return Verdict.Kept;
                break;
            case IEventSymbol @event:
                if (@event.IsOverride || IsImplementation(@event)) return Verdict.Kept;
                break;
            case IFieldSymbol field:
                if (field.AssociatedSymbol is not null) return Verdict.Kept;
                if (field.ContainingType?.TypeKind == TypeKind.Enum && !enumMembers) return Verdict.OutOfScope;
                break;
            default:
                return Verdict.Kept;
        }
        if (IsPublicSurface(symbol) && !checkPublic) return Verdict.OutOfScope;
        return Verdict.Check;
    }

    /// <summary>Visible outside its assembly: public or protected all the way out, and protected only where a type can derive from it.</summary>
    public static bool IsPublicSurface(ISymbol symbol)
    {
        for (var current = symbol; current is not null && current is not INamespaceSymbol; current = current.ContainingType)
        {
            switch (current.DeclaredAccessibility)
            {
                case Accessibility.Public:
                    break;
                case Accessibility.Protected or Accessibility.ProtectedOrInternal:
                    if (current.ContainingType is { IsSealed: true }) return false;
                    break;
                default:
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// A type the runtime or a framework enters: it has a Main method, or a member with an attribute such as [Fact] or
    /// [ModuleInitializer], or holds a type that does.
    /// </summary>
    public static bool HasEntryPoint(INamedTypeSymbol type)
    {
        foreach (var member in type.GetMembers())
        {
            if (member.IsImplicitlyDeclared) continue;
            if (member is IMethodSymbol { Name: "Main", IsStatic: true, MethodKind: MethodKind.Ordinary }) return true;
            if (member.GetAttributes().Any(IsBinding)) return true;
            if (member is INamedTypeSymbol nested && (nested.GetAttributes().Any(IsBinding) || HasEntryPoint(nested))) return true;
        }
        return false;
    }

    // ShouldSerializeX() and ResetX() beside a property X: the designer and XmlSerializer find them by name.
    private static bool IsDesignerPair(IMethodSymbol method)
    {
        string? property = method.Name.StartsWith("ShouldSerialize", StringComparison.Ordinal) ? method.Name["ShouldSerialize".Length..]
            : method.Name.StartsWith("Reset", StringComparison.Ordinal) ? method.Name["Reset".Length..] : null;
        return property is { Length: > 0 } && method.Parameters.IsEmpty && method.ContainingType.GetMembers(property).Any(member => member is IPropertySymbol);
    }

    private static bool DerivesFrom(INamedTypeSymbol type, string metadataName)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
            if (current.ToDisplayString() == metadataName) return true;
        return false;
    }

    /// <summary>Implements a member of an interface the type has, explicitly or implicitly.</summary>
    private static bool IsImplementation(ISymbol member)
    {
        switch (member)
        {
            case IMethodSymbol { ExplicitInterfaceImplementations.IsEmpty: false }:
            case IPropertySymbol { ExplicitInterfaceImplementations.IsEmpty: false }:
            case IEventSymbol { ExplicitInterfaceImplementations.IsEmpty: false }:
                return true;
        }
        var type = member.ContainingType;
        if (type is null) return false;
        foreach (var @interface in type.AllInterfaces)
        foreach (var required in @interface.GetMembers(member.Name))
            if (type.FindImplementationForInterfaceMember(required) is { } implementation
                && SymbolEqualityComparer.Default.Equals(implementation.OriginalDefinition, member.OriginalDefinition)) return true;
        return false;
    }

    /// <summary>A method declared partial whose other part the compiler has not seen, as when a source generator did not run.</summary>
    private static bool IsWrittenPartial(IMethodSymbol method) => method.DeclaringSyntaxReferences.Any(reference =>
        reference.GetSyntax() is Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax declaration
        && declaration.Modifiers.Any(modifier => modifier.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PartialKeyword)));
}
