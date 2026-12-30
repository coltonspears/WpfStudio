using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// A request to show in a tab, and where it was saved, if it was.
/// </summary>
public sealed record OpenedRequest(ApiRequest Request)
{
    /// <summary>
    /// The collection whose variables, sign-in and proxy the request uses. Null for none.
    /// </summary>
    public string? CollectionId { get; init; }

    /// <summary>
    /// The saved request that the tab edits. Null for one that is not saved yet.
    /// </summary>
    public string? SavedRequestId { get; init; }

    /// <summary>
    /// The request holds changes that are not saved.
    /// </summary>
    public bool IsDirty { get; init; }
}
