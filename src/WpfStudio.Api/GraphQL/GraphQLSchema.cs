namespace WpfStudio.Api.GraphQL;

public enum GraphQLTypeKind { Scalar, Object, Interface, Union, Enum, InputObject }

/// <summary>A reference to a type with its list and non-null wrappers, as in <c>[User!]!</c>.</summary>
public sealed class GraphQLTypeRef : IEquatable<GraphQLTypeRef>
{
    private GraphQLTypeRef(string? name, GraphQLTypeRef? ofType, bool isList, bool isNonNull)
    {
        Name = name;
        OfType = ofType;
        IsList = isList;
        IsNonNull = isNonNull;
    }

    /// <summary>The type's name; null for a list or non-null wrapper.</summary>
    public string? Name { get; }
    public GraphQLTypeRef? OfType { get; }
    public bool IsList { get; }
    public bool IsNonNull { get; }
    /// <summary>The name inside every wrapper: <c>User</c> for <c>[User!]!</c>.</summary>
    public string NamedType => Name ?? OfType?.NamedType ?? "";
    /// <summary>Without a non-null wrapper: <c>[User!]</c> for <c>[User!]!</c>.</summary>
    public GraphQLTypeRef Nullable => IsNonNull && OfType is not null ? OfType : this;
    /// <summary>The type of a list's items, or the type itself when it is not a list.</summary>
    public GraphQLTypeRef ItemType => Nullable.IsList && Nullable.OfType is not null ? Nullable.OfType : this;

    public static GraphQLTypeRef Named(string name) => new(name, null, false, false);
    public static GraphQLTypeRef ListOf(GraphQLTypeRef type) => new(null, type, true, false);
    public static GraphQLTypeRef NonNullOf(GraphQLTypeRef type) => type.IsNonNull ? type : new(null, type, false, true);

    public override string ToString() => IsNonNull ? OfType + "!" : IsList ? "[" + OfType + "]" : Name ?? "";
    public bool Equals(GraphQLTypeRef? other) => other is not null && ToString() == other.ToString();
    public override bool Equals(object? obj) => Equals(obj as GraphQLTypeRef);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ToString());
}

/// <summary>An argument, an input object's field, or a directive's argument.</summary>
public sealed class GraphQLInputValue
{
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public required GraphQLTypeRef Type { get; init; }
    /// <summary>As GraphQL text, such as <c>10</c> or <c>"en"</c>; null when there is none.</summary>
    public string? DefaultValue { get; init; }
    public bool IsDeprecated { get; init; }
    /// <summary>A non-null value with no default: it must be given.</summary>
    public bool IsRequired => Type.IsNonNull && DefaultValue is null;
}

public sealed class GraphQLFieldDefinition
{
    private Dictionary<string, GraphQLInputValue>? _arguments;
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public IReadOnlyList<GraphQLInputValue> Arguments { get; init; } = [];
    public required GraphQLTypeRef Type { get; init; }
    public bool IsDeprecated { get; init; }
    public string? DeprecationReason { get; init; }
    public GraphQLInputValue? Argument(string name) => (_arguments ??= Index(Arguments)).GetValueOrDefault(name);
    internal void Freeze() => _arguments ??= Index(Arguments);

    internal static Dictionary<string, GraphQLInputValue> Index(IReadOnlyList<GraphQLInputValue> values)
    {
        var index = new Dictionary<string, GraphQLInputValue>(values.Count, StringComparer.Ordinal);
        foreach (var value in values) index.TryAdd(value.Name, value);
        return index;
    }
}

public sealed class GraphQLEnumValue
{
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public bool IsDeprecated { get; init; }
    public string? DeprecationReason { get; init; }
}

public sealed class GraphQLNamedType
{
    private Dictionary<string, GraphQLFieldDefinition>? _fields;
    private Dictionary<string, GraphQLInputValue>? _inputFields;
    private HashSet<string>? _enumValues;

    public required string Name { get; init; }
    public GraphQLTypeKind Kind { get; init; }
    public string Description { get; init; } = "";
    public List<GraphQLFieldDefinition> Fields { get; init; } = [];
    public List<GraphQLInputValue> InputFields { get; init; } = [];
    public List<GraphQLEnumValue> EnumValues { get; init; } = [];
    /// <summary>For an object or interface, the interfaces it implements.</summary>
    public List<string> Interfaces { get; init; } = [];
    /// <summary>For a union, its members; for an interface, the types that implement it.</summary>
    public List<string> PossibleTypes { get; init; } = [];

    public bool HasFields => Kind is GraphQLTypeKind.Object or GraphQLTypeKind.Interface;
    public bool IsComposite => Kind is GraphQLTypeKind.Object or GraphQLTypeKind.Interface or GraphQLTypeKind.Union;
    public bool IsLeaf => Kind is GraphQLTypeKind.Scalar or GraphQLTypeKind.Enum;
    public bool IsInput => Kind is GraphQLTypeKind.Scalar or GraphQLTypeKind.Enum or GraphQLTypeKind.InputObject;
    public bool IsBuiltIn => Name.StartsWith("__", StringComparison.Ordinal);

    public GraphQLFieldDefinition? Field(string name) => _fields?.GetValueOrDefault(name);
    public GraphQLInputValue? InputField(string name) => _inputFields?.GetValueOrDefault(name);
    public bool HasEnumValue(string name) => _enumValues?.Contains(name) == true;

    public string KindLabel => Kind switch
    {
        GraphQLTypeKind.Object => "type", GraphQLTypeKind.Interface => "interface", GraphQLTypeKind.Union => "union",
        GraphQLTypeKind.Enum => "enum", GraphQLTypeKind.InputObject => "input", _ => "scalar",
    };

    // Built once when the schema is made, so lookups while typing are dictionary reads that any thread may make.
    internal void Freeze()
    {
        _fields = new Dictionary<string, GraphQLFieldDefinition>(Fields.Count, StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            field.Freeze();
            _fields.TryAdd(field.Name, field);
        }
        _inputFields = GraphQLFieldDefinition.Index(InputFields);
        _enumValues = new HashSet<string>(EnumValues.Select(value => value.Name), StringComparer.Ordinal);
    }
}

public sealed class GraphQLDirectiveDefinition
{
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public IReadOnlyList<GraphQLInputValue> Arguments { get; init; } = [];
    public IReadOnlyList<string> Locations { get; init; } = [];
    public GraphQLInputValue? Argument(string name) => Arguments.FirstOrDefault(argument => argument.Name == name);
}

/// <summary>Why a schema could not be read; the message says what to do.</summary>
public sealed class GraphQLSchemaException : Exception
{
    public GraphQLSchemaException() { }
    public GraphQLSchemaException(string message) : base(message) { }
    public GraphQLSchemaException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// What a GraphQL server offers: its types, their fields and arguments, and its root types. It is indexed once when it
/// is made and never changes afterwards, so completion and checking while typing read it from any thread without
/// parsing it again.
/// </summary>
public sealed class GraphQLSchema
{
    private static readonly string[] BuiltInScalars = ["Int", "Float", "String", "Boolean", "ID"];
    private readonly Dictionary<string, GraphQLNamedType> _types;
    private readonly Dictionary<string, GraphQLDirectiveDefinition> _directives;
    private readonly Dictionary<string, List<string>> _implementations;

    internal GraphQLSchema(IEnumerable<GraphQLNamedType> types, string? queryType, string? mutationType, string? subscriptionType, IEnumerable<GraphQLDirectiveDefinition> directives)
    {
        _types = new Dictionary<string, GraphQLNamedType>(StringComparer.Ordinal);
        foreach (var type in types) _types[type.Name] = type;
        foreach (var name in BuiltInScalars) _types.TryAdd(name, new GraphQLNamedType { Name = name, Kind = GraphQLTypeKind.Scalar });
        _directives = new Dictionary<string, GraphQLDirectiveDefinition>(StringComparer.Ordinal);
        foreach (var directive in directives) _directives[directive.Name] = directive;
        foreach (var directive in StandardDirectives()) _directives.TryAdd(directive.Name, directive);
        foreach (var type in _types.Values) type.Freeze();
        // Interfaces from SDL do not list who implements them; introspection does. Either way this answers "which types can this be".
        _implementations = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var type in _types.Values)
            foreach (var implemented in type.Interfaces)
            {
                if (!_implementations.TryGetValue(implemented, out var list)) _implementations[implemented] = list = [];
                list.Add(type.Name);
            }
        QueryType = Exists(queryType) ?? Exists("Query");
        MutationType = Exists(mutationType) ?? (mutationType is null ? Exists("Mutation") : null);
        SubscriptionType = Exists(subscriptionType) ?? (subscriptionType is null ? Exists("Subscription") : null);
        TypeNames = _types.Keys.Order(StringComparer.Ordinal).ToArray();
    }

    private string? Exists(string? name) => name is not null && _types.ContainsKey(name) ? name : null;

    public string? QueryType { get; }
    public string? MutationType { get; }
    public string? SubscriptionType { get; }
    /// <summary>Every type's name, sorted.</summary>
    public IReadOnlyList<string> TypeNames { get; }
    public int TypeCount => _types.Count;
    public IEnumerable<GraphQLNamedType> Types => TypeNames.Select(name => _types[name]);
    public IEnumerable<GraphQLDirectiveDefinition> Directives => _directives.Values;

    public GraphQLNamedType? Type(string? name) => name is null ? null : _types.GetValueOrDefault(name);
    public GraphQLDirectiveDefinition? Directive(string name) => _directives.GetValueOrDefault(name);

    public GraphQLNamedType? RootType(GraphQLOperationKind kind) => Type(kind switch
    {
        GraphQLOperationKind.Mutation => MutationType,
        GraphQLOperationKind.Subscription => SubscriptionType,
        _ => QueryType,
    });

    /// <summary>The object types a value of this type can be: itself for an object, the members of a union, the implementations of an interface.</summary>
    public IReadOnlyList<string> PossibleTypes(GraphQLNamedType type) => type.Kind switch
    {
        GraphQLTypeKind.Object => [type.Name],
        GraphQLTypeKind.Union => type.PossibleTypes,
        GraphQLTypeKind.Interface => type.PossibleTypes.Count > 0 ? type.PossibleTypes : _implementations.GetValueOrDefault(type.Name) ?? [],
        _ => [],
    };

    /// <summary>The definition of a field, including <c>__typename</c> everywhere and <c>__schema</c> and <c>__type</c> on the query type.</summary>
    public GraphQLFieldDefinition? Field(GraphQLNamedType type, string name)
    {
        if (name == "__typename" && type.IsComposite) return TypeNameField;
        if (type.Name == QueryType && name is "__schema" or "__type") return name == "__schema" ? SchemaField : TypeField;
        return type.Field(name);
    }

    private static readonly GraphQLFieldDefinition TypeNameField = new() { Name = "__typename", Type = GraphQLTypeRef.NonNullOf(GraphQLTypeRef.Named("String")), Description = "The name of the object's type." };
    private static readonly GraphQLFieldDefinition SchemaField = new() { Name = "__schema", Type = GraphQLTypeRef.NonNullOf(GraphQLTypeRef.Named("__Schema")), Description = "The schema itself, for introspection." };

    private static readonly GraphQLFieldDefinition TypeField = new()
    {
        Name = "__type", Type = GraphQLTypeRef.Named("__Type"), Description = "A type of the schema by name, for introspection.",
        Arguments = [new GraphQLInputValue { Name = "name", Type = GraphQLTypeRef.NonNullOf(GraphQLTypeRef.Named("String")) }],
    };

    private static IEnumerable<GraphQLDirectiveDefinition> StandardDirectives()
    {
        var condition = new[] { new GraphQLInputValue { Name = "if", Type = GraphQLTypeRef.NonNullOf(GraphQLTypeRef.Named("Boolean")) } };
        string[] where = ["FIELD", "FRAGMENT_SPREAD", "INLINE_FRAGMENT"];
        yield return new GraphQLDirectiveDefinition { Name = "include", Description = "Includes this part only when the argument is true.", Arguments = condition, Locations = where };
        yield return new GraphQLDirectiveDefinition { Name = "skip", Description = "Leaves this part out when the argument is true.", Arguments = condition, Locations = where };
    }

    public static GraphQLSchema FromIntrospection(string json) => GraphQLIntrospection.ReadSchema(json);
    public static GraphQLSchema FromSdl(string sdl) => GraphQLSdlReader.Read(sdl);

    /// <summary>Reads either form: introspection JSON when the text starts with { and SDL otherwise.</summary>
    public static GraphQLSchema Read(string text) => text.TrimStart().StartsWith('{') ? FromIntrospection(text) : FromSdl(text);
}
