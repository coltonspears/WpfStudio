using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Api.GraphQL;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The schema beside the query: the root types' fields as a tree whose ticks build the query, a search over every
/// type and field, and the details of what is selected. Children are made when a node is first expanded and the search
/// index when the first search is typed, so a schema of thousands of types opens at once.
/// </summary>
public sealed partial class GraphQLExplorerViewModel : ObservableObject
{
    /// <summary>The most search results listed; the rest are counted.</summary>
    public const int MaxResults = 300;
    internal static TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(150);
    private readonly GraphQLEditorViewModel _editor;
    private CancellationTokenSource? _search;
    private Task<GraphQLExplorerResult[]>? _index;

    internal GraphQLExplorerViewModel(GraphQLEditorViewModel editor, GraphQLSchema schema)
    {
        _editor = editor;
        Schema = schema;
        var roots = new List<GraphQLExplorerNode>();
        foreach (var kind in new[] { GraphQLOperationKind.Query, GraphQLOperationKind.Mutation, GraphQLOperationKind.Subscription })
            if (schema.RootType(kind) is { } type) roots.Add(GraphQLExplorerNode.Root(this, kind, type));
        Roots = roots;
        if (roots.Count > 0) roots[0].IsExpanded = true;
    }

    public GraphQLSchema Schema { get; }
    public IReadOnlyList<GraphQLExplorerNode> Roots { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching))]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<GraphQLExplorerResult> Results { get; private set; } = [];

    [ObservableProperty]
    public partial string ResultNote { get; private set; } = "";

    /// <summary>What the details panel shows: a tree node or a search result.</summary>
    [ObservableProperty]
    public partial object? Selected { get; set; }

    [ObservableProperty]
    public partial string DetailsTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string Details { get; private set; } = "Tick fields to add them to the query. Select one to read about it.";

    public bool IsSearching => Search.Trim().Length > 0;

    internal GraphQLDocument? Document => _editor.Document;
    internal string? Operation => _editor.SelectedOperation;
    internal void Toggle(GraphQLFieldPath path, bool include) => _editor.ToggleField(path, include);

    /// <summary>Ticks the fields the query selects, for the nodes that have been made.</summary>
    internal void RefreshTicks(GraphQLDocument document, string? operation)
    {
        foreach (var root in Roots) root.RefreshTicks(document, operation);
    }

    partial void OnSelectedChanged(object? value)
    {
        switch (value)
        {
            case GraphQLExplorerNode { Field: { } field } node:
                Describe(node.Parent.Name + "." + field.Name, field, Schema.Type(field.Type.NamedType));
                break;
            case GraphQLExplorerNode node:
                DescribeType(Schema.Type(node.TypeName));
                break;
            case GraphQLExplorerResult { FieldName: { } fieldName } result:
                var owner = Schema.Type(result.TypeName);
                if (owner?.Field(fieldName) is { } definition)
                {
                    Describe(owner.Name + "." + fieldName, definition, Schema.Type(definition.Type.NamedType));
                }
                else if (owner?.InputField(fieldName) is { } input)
                {
                    DetailsTitle = owner.Name + "." + fieldName;
                    Details = input.Type + (input.DefaultValue is null ? "" : " = " + input.DefaultValue) + Paragraph(input.Description);
                }
                else if (owner?.EnumValues.FirstOrDefault(enumValue => enumValue.Name == fieldName) is { } enumValue)
                {
                    DetailsTitle = owner.Name + "." + fieldName;
                    Details = "A value of " + owner.Name + Paragraph(enumValue.Description) + (enumValue.IsDeprecated ? Paragraph("Deprecated: " + enumValue.DeprecationReason) : "");
                }
                break;
            case GraphQLExplorerResult result:
                DescribeType(Schema.Type(result.TypeName));
                break;
        }
    }

    private void Describe(string title, GraphQLFieldDefinition field, GraphQLNamedType? type)
    {
        DetailsTitle = title;
        var text = new StringBuilder(GraphQLCompletion.Signature(field));
        text.Append(Paragraph(field.Description));
        if (field.IsDeprecated) text.Append(Paragraph("Deprecated: " + (field.DeprecationReason ?? "no longer supported")));
        if (field.Arguments.Count > 0)
        {
            text.Append("\n\nArguments:");
            foreach (var argument in field.Arguments)
                text.Append("\n  ").Append(argument.Name).Append(": ").Append(argument.Type).Append(argument.DefaultValue is null ? "" : " = " + argument.DefaultValue)
                    .Append(argument.IsRequired ? "  (required: becomes a variable when ticked)" : "").Append(argument.Description.Length > 0 ? " — " + argument.Description : "");
        }
        if (type is not null && type.Description.Length > 0) text.Append(Paragraph(type.Name + ": " + type.Description));
        Details = text.ToString();
    }

    private void DescribeType(GraphQLNamedType? type)
    {
        if (type is null) return;
        DetailsTitle = type.KindLabel + " " + type.Name;
        var text = new StringBuilder(type.Description.Length > 0 ? type.Description : "No description.");
        if (type.Interfaces.Count > 0) text.Append(Paragraph("Implements " + string.Join(", ", type.Interfaces)));
        var possible = Schema.PossibleTypes(type);
        if (type.Kind is GraphQLTypeKind.Union or GraphQLTypeKind.Interface && possible.Count > 0) text.Append(Paragraph("Can be " + string.Join(", ", possible)));
        if (type.Kind == GraphQLTypeKind.Enum) text.Append(Paragraph("Values: " + string.Join(", ", type.EnumValues.Select(value => value.Name))));
        if (type.HasFields) text.Append(Paragraph(type.Fields.Count + (type.Fields.Count == 1 ? " field: " : " fields: ") + string.Join(", ", type.Fields.Take(40).Select(field => field.Name)) + (type.Fields.Count > 40 ? ", …" : "")));
        if (type.Kind == GraphQLTypeKind.InputObject) text.Append(Paragraph("Fields: " + string.Join(", ", type.InputFields.Select(field => field.Name + ": " + field.Type))));
        Details = text.ToString();
    }

    private static string Paragraph(string text) => text.Length == 0 ? "" : "\n\n" + text;

    // ------------------------------------------------------------------ search

    partial void OnSearchChanged(string value)
    {
        _search?.Cancel();
        _search?.Dispose();
        var pending = _search = new CancellationTokenSource();
        SearchLaterAsync(value.Trim(), pending.Token).Forget(fault => ResultNote = "The search failed: " + fault.Message);
    }

    private async Task SearchLaterAsync(string text, CancellationToken cancellationToken)
    {
        if (text.Length == 0)
        {
            Results = [];
            ResultNote = "";
            return;
        }
        try
        {
            await Task.Delay(SearchDelay, cancellationToken);
            var index = _index ??= Task.Run(BuildIndex, CancellationToken.None);
            var (results, total) = await Task.Run(async () => Find(await index, text, cancellationToken), cancellationToken);
            Results = results;
            ResultNote = total == 0 ? "Nothing in the schema is called that." : total > results.Count ? $"The first {results.Count} of {total:N0} matches." : "";
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Every type, field, input field and enum value, made once from the schema.</summary>
    private GraphQLExplorerResult[] BuildIndex()
    {
        var entries = new List<GraphQLExplorerResult>(Schema.TypeCount * 8);
        foreach (var type in Schema.Types.Where(type => !type.IsBuiltIn))
        {
            entries.Add(new GraphQLExplorerResult(type.Name, type.KindLabel, type.Description, type.Name, null));
            foreach (var field in type.Fields) entries.Add(new GraphQLExplorerResult(type.Name + "." + field.Name, field.Type.ToString(), field.Description, type.Name, field.Name));
            foreach (var field in type.InputFields) entries.Add(new GraphQLExplorerResult(type.Name + "." + field.Name, field.Type.ToString(), field.Description, type.Name, field.Name));
            foreach (var value in type.EnumValues) entries.Add(new GraphQLExplorerResult(type.Name + "." + value.Name, type.Name, value.Description, type.Name, value.Name));
        }
        return [.. entries];
    }

    // Names that start with the text first, then names that contain it; each group in schema order.
    internal static (IReadOnlyList<GraphQLExplorerResult> Results, int Total) Find(GraphQLExplorerResult[] index, string text, CancellationToken cancellationToken)
    {
        var starts = new List<GraphQLExplorerResult>();
        var contains = new List<GraphQLExplorerResult>();
        int total = 0;
        for (int i = 0; i < index.Length; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            var entry = index[i];
            var at = entry.Label.IndexOf(text, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            total++;
            var nameStart = entry.FieldName is null ? 0 : entry.TypeName.Length + 1;
            if (at == 0 || at == nameStart)
            {
                if (starts.Count < MaxResults)
                    starts.Add(entry);
            }
            else if (contains.Count < MaxResults)
            {
                contains.Add(entry);
            }
        }
        return ([.. starts.Concat(contains).Take(MaxResults)], total);
    }
}

/// <summary>A search result: a type, or one of its fields, input fields or enum values.</summary>
public sealed record GraphQLExplorerResult(string Label, string Detail, string Description, string TypeName, string? FieldName);

/// <summary>A root type or a field in the explorer's tree. Ticking a field adds it, with the path above it, to the query.</summary>
public sealed partial class GraphQLExplorerNode : ObservableObject
{
    private readonly GraphQLExplorerViewModel _explorer;
    private bool _isChecked;
    private bool _childrenMade;

    private GraphQLExplorerNode(GraphQLExplorerViewModel explorer, GraphQLNamedType parent, GraphQLFieldDefinition? field, GraphQLFieldPath? path, string typeName)
    {
        _explorer = explorer;
        Parent = parent;
        Field = field;
        Path = path;
        TypeName = typeName;
        var type = explorer.Schema.Type(typeName);
        HasFields = type is { IsComposite: true };
        // A placeholder child shows the expander; the real children are made when it is opened.
        if (HasFields) Children.Add(Placeholder(explorer));
    }

    private static GraphQLExplorerNode Placeholder(GraphQLExplorerViewModel explorer) => new(explorer);

    private GraphQLExplorerNode(GraphQLExplorerViewModel explorer)
    {
        _explorer = explorer;
        Parent = null!;
        TypeName = "";
        IsPlaceholder = true;
    }

    internal static GraphQLExplorerNode Root(GraphQLExplorerViewModel explorer, GraphQLOperationKind kind, GraphQLNamedType type) =>
        new(explorer, type, null, new GraphQLFieldPath(kind, []), type.Name) { Label = kind.ToString(), Detail = type.Name, Description = type.Description };

    public GraphQLNamedType Parent { get; }
    public GraphQLFieldDefinition? Field { get; }
    /// <summary>From the root to this field; for a root, its kind and no fields.</summary>
    public GraphQLFieldPath? Path { get; }
    public string TypeName { get; }
    public bool HasFields { get; }
    public bool IsPlaceholder { get; }
    public bool IsField => Field is not null;
    public string Label { get; private init; } = "";
    /// <summary>The field's type, with its arguments when it has any.</summary>
    public string Detail { get; private init; } = "";
    public string Description { get; private init; } = "";
    public bool IsDeprecated => Field?.IsDeprecated == true;
    public ObservableCollection<GraphQLExplorerNode> Children { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value) MakeChildren();
    }

    /// <summary>Ticked when the query selects this field; ticking adds it, unticking removes it.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value || Path is not { Fields.Count: > 0 } path) return;
            _isChecked = value;
            OnPropertyChanged();
            _explorer.Toggle(path, value);
        }
    }

    private void MakeChildren()
    {
        if (_childrenMade || Path is null) return;
        _childrenMade = true;
        Children.Clear();
        if (_explorer.Schema.Type(TypeName) is not { HasFields: true } type) return;
        foreach (var field in type.Fields)
        {
            var node = new GraphQLExplorerNode(_explorer, type, field, Path with { Fields = [.. Path.Fields, field.Name] }, field.Type.NamedType)
            {
                Label = field.Name,
                Detail = field.Arguments.Count == 0 ? field.Type.ToString() : GraphQLCompletion.Signature(field),
                Description = field.Description,
            };
            Children.Add(node);
        }
        if (_explorer.Document is { } document) RefreshTicks(document, _explorer.Operation);
    }

    internal void RefreshTicks(GraphQLDocument document, string? operation)
    {
        if (IsPlaceholder) return;
        if (Path is { Fields.Count: > 0 } path)
        {
            var ticked = GraphQLQueryBuilder.Contains(document, operation, path);
            if (ticked != _isChecked)
            {
                _isChecked = ticked;
                OnPropertyChanged(nameof(IsChecked));
            }
            // Below a field that is not selected nothing is: its made children need no lookups.
            if (!ticked)
            {
                foreach (var child in Children) child.Clear();
                return;
            }
        }
        foreach (var child in Children) child.RefreshTicks(document, operation);
    }

    private void Clear()
    {
        if (IsPlaceholder) return;
        if (_isChecked)
        {
            _isChecked = false;
            OnPropertyChanged(nameof(IsChecked));
        }
        foreach (var child in Children) child.Clear();
    }

    public override string ToString() => Label;
}
