namespace WpfStudio.Api.GraphQL;

public enum GraphQLOperationKind { Query, Mutation, Subscription }

/// <summary>A part of a parsed document and the span of text it came from. <see cref="End"/> is just past its last character.</summary>
public abstract class GraphQLNode
{
    public int Start { get; internal set; }
    public int End { get; internal set; }
    public bool Contains(int offset) => offset >= Start && offset <= End;
}

/// <summary>A name as written. Empty, with the offset where it was expected, when it is missing.</summary>
public sealed class GraphQLName : GraphQLNode
{
    public string Value { get; internal set; } = "";
    public bool IsMissing => Value.Length == 0;
    public override string ToString() => Value;
}

/// <summary>
/// A GraphQL query document as parsed while it is typed: it always parses, problems are listed in <see cref="Errors"/>,
/// and a part left open runs to where the parser stopped (the end of the text for unclosed braces).
/// </summary>
public sealed class GraphQLDocument
{
    public string Text { get; internal init; } = "";
    public List<GraphQLDefinition> Definitions { get; } = [];
    public List<GraphQLDiagnostic> Errors { get; } = [];
    public IEnumerable<GraphQLOperation> Operations => Definitions.OfType<GraphQLOperation>();
    public IEnumerable<GraphQLFragment> Fragments => Definitions.OfType<GraphQLFragment>();
    public GraphQLFragment? Fragment(string name) => Fragments.FirstOrDefault(fragment => fragment.Name.Value == name);

    /// <summary>The operation that would run when <paramref name="operationName"/> is sent: the named one, or the only one.</summary>
    public GraphQLOperation? OperationNamed(string? operationName)
    {
        var operations = Operations.ToList();
        if (!string.IsNullOrEmpty(operationName)) return operations.FirstOrDefault(operation => operation.Name?.Value == operationName) ?? (operations.Count == 1 ? operations[0] : null);
        return operations.Count == 1 ? operations[0] : operations.FirstOrDefault();
    }

    public static GraphQLDocument Parse(string text) => new GraphQLParser(text).ParseDocument();
}

public abstract class GraphQLDefinition : GraphQLNode
{
    public List<GraphQLDirective> Directives { get; } = [];
    public GraphQLSelectionSet? SelectionSet { get; internal set; }
}

public sealed class GraphQLOperation : GraphQLDefinition
{
    public GraphQLOperationKind Kind { get; internal set; }
    /// <summary>True for the <c>{ … }</c> form, which is a query with no keyword, name or variables.</summary>
    public bool IsShorthand { get; internal set; }
    /// <summary>Where the keyword (query, mutation, subscription) ends; the start for the shorthand form.</summary>
    public int KeywordEnd { get; internal set; }
    public GraphQLName? Name { get; internal set; }
    public List<GraphQLVariableDefinition> Variables { get; } = [];
    /// <summary>The parentheses of the variable definitions, or null when there are none.</summary>
    public GraphQLNode? VariableList { get; internal set; }
    public GraphQLVariableDefinition? Variable(string name) => Variables.FirstOrDefault(variable => variable.Name.Value == name);
    public string KindKeyword => Kind switch { GraphQLOperationKind.Mutation => "mutation", GraphQLOperationKind.Subscription => "subscription", _ => "query" };
}

public sealed class GraphQLFragment : GraphQLDefinition
{
    public GraphQLName Name { get; internal set; } = new();
    /// <summary>Where the word <c>on</c> ends, or -1 when it is missing.</summary>
    public int OnEnd { get; internal set; } = -1;
    public GraphQLName? TypeCondition { get; internal set; }
}

public sealed class GraphQLSelectionSet : GraphQLNode
{
    public List<GraphQLSelection> Selections { get; } = [];
    public bool IsClosed { get; internal set; }
    /// <summary>True when an offset is between the braces, where a selection can be typed.</summary>
    public bool Encloses(int offset) => offset > Start && (IsClosed ? offset < End : offset <= End);
}

public abstract class GraphQLSelection : GraphQLNode
{
    public List<GraphQLDirective> Directives { get; } = [];
}

public sealed class GraphQLField : GraphQLSelection
{
    public GraphQLName? Alias { get; internal set; }
    public GraphQLName Name { get; internal set; } = new();
    public GraphQLArgumentList? Arguments { get; internal set; }
    public GraphQLSelectionSet? SelectionSet { get; internal set; }
    public string ResponseName => Alias?.Value ?? Name.Value;
    public GraphQLArgument? Argument(string name) => Arguments?.Items.FirstOrDefault(argument => argument.Name.Value == name);
}

public sealed class GraphQLFragmentSpread : GraphQLSelection
{
    public GraphQLName Name { get; internal set; } = new();
}

public sealed class GraphQLInlineFragment : GraphQLSelection
{
    public int OnEnd { get; internal set; } = -1;
    public GraphQLName? TypeCondition { get; internal set; }
    public GraphQLSelectionSet? SelectionSet { get; internal set; }
}

/// <summary>Parenthesized arguments of a field or directive.</summary>
public sealed class GraphQLArgumentList : GraphQLNode
{
    public List<GraphQLArgument> Items { get; } = [];
    public bool IsClosed { get; internal set; }
    public bool Encloses(int offset) => offset > Start && (IsClosed ? offset < End : offset <= End);
}

/// <summary>An argument or an input object's field: <c>name: value</c>.</summary>
public sealed class GraphQLArgument : GraphQLNode
{
    public GraphQLName Name { get; internal set; } = new();
    /// <summary>Just past the colon, or -1 when there is none yet.</summary>
    public int ColonEnd { get; internal set; } = -1;
    public GraphQLValue? Value { get; internal set; }
}

public sealed class GraphQLDirective : GraphQLNode
{
    public GraphQLName Name { get; internal set; } = new();
    public GraphQLArgumentList? Arguments { get; internal set; }
}

public sealed class GraphQLVariableDefinition : GraphQLNode
{
    /// <summary>The name without its <c>$</c>.</summary>
    public GraphQLName Name { get; internal set; } = new();
    public int ColonEnd { get; internal set; } = -1;
    public GraphQLTypeNode? Type { get; internal set; }
    public GraphQLValue? DefaultValue { get; internal set; }
    public List<GraphQLDirective> Directives { get; } = [];
}

/// <summary>A type as written: <c>ID</c>, <c>[String!]</c>, <c>Int!</c>.</summary>
public abstract class GraphQLTypeNode : GraphQLNode
{
    public abstract GraphQLTypeRef ToTypeRef();
}

public sealed class GraphQLNamedTypeNode : GraphQLTypeNode
{
    public GraphQLName Name { get; internal set; } = new();
    public override GraphQLTypeRef ToTypeRef() => GraphQLTypeRef.Named(Name.Value);
}

public sealed class GraphQLListTypeNode : GraphQLTypeNode
{
    public GraphQLTypeNode? OfType { get; internal set; }
    public override GraphQLTypeRef ToTypeRef() => GraphQLTypeRef.ListOf(OfType?.ToTypeRef() ?? GraphQLTypeRef.Named(""));
}

public sealed class GraphQLNonNullTypeNode : GraphQLTypeNode
{
    public GraphQLTypeNode OfType { get; internal set; } = new GraphQLNamedTypeNode();
    public override GraphQLTypeRef ToTypeRef() => GraphQLTypeRef.NonNullOf(OfType.ToTypeRef());
}

public abstract class GraphQLValue : GraphQLNode { }

public sealed class GraphQLVariableValue : GraphQLValue
{
    public GraphQLName Name { get; internal set; } = new();
}

public enum GraphQLScalarKind { Int, Float, String, Boolean, Null, Enum }

public sealed class GraphQLScalarValue : GraphQLValue
{
    public GraphQLScalarKind Kind { get; internal set; }
    /// <summary>As written: a string keeps its quotes.</summary>
    public string Text { get; internal set; } = "";
}

public sealed class GraphQLListValue : GraphQLValue
{
    public List<GraphQLValue> Items { get; } = [];
    public bool IsClosed { get; internal set; }
    public bool Encloses(int offset) => offset > Start && (IsClosed ? offset < End : offset <= End);
}

public sealed class GraphQLObjectValue : GraphQLValue
{
    public List<GraphQLArgument> Fields { get; } = [];
    public bool IsClosed { get; internal set; }
    public bool Encloses(int offset) => offset > Start && (IsClosed ? offset < End : offset <= End);
}
