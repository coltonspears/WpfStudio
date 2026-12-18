using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

public sealed partial class ApiRequestTabViewModel
{
    private GraphQLEditorViewModel? _graphQL;

    /// <summary>The GraphQL body's schema, completion, checks and explorer. Made when the body editor first asks for it, and idle until it is shown.</summary>
    public GraphQLEditorViewModel GraphQL => _graphQL ??= new GraphQLEditorViewModel(this, _owner);

    /// <summary>Which operation of a GraphQL document with several is sent; null for none.</summary>
    [ObservableProperty] public partial string? GraphQLOperation { get; set; }

    partial void OnGraphQLOperationChanged(string? value) => Edited();

    /// <summary>
    /// Choosing the GraphQL body on a request that is still a GET makes it a POST: a new request starts as a GET, which
    /// would put the whole query in the address, and servers refuse mutations (and often every query) sent that way.
    /// GET can be chosen again afterwards for a server that wants it; a saved request is loaded as it was saved.
    /// </summary>
    partial void OnBodyModeChanged(BodyMode value)
    {
        GrpcBodyModeChanged(value);
        if (_loading || value != BodyMode.GraphQL || !Method.Trim().Equals("GET", StringComparison.OrdinalIgnoreCase)) return;
        Method = "POST";
        _owner.Report("GraphQL is sent as a POST. Choose GET to send the query in the address instead.");
    }
}
