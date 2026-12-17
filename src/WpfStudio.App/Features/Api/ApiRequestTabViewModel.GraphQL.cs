using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.App.Features.Api;

public sealed partial class ApiRequestTabViewModel
{
    private GraphQLEditorViewModel? _graphQL;

    /// <summary>The GraphQL body's schema, completion, checks and explorer. Made when the body editor first asks for it, and idle until it is shown.</summary>
    public GraphQLEditorViewModel GraphQL => _graphQL ??= new GraphQLEditorViewModel(this, _owner);

    /// <summary>Which operation of a GraphQL document with several is sent; null for none.</summary>
    [ObservableProperty] public partial string? GraphQLOperation { get; set; }

    partial void OnGraphQLOperationChanged(string? value) => Edited();
}
