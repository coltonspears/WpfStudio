namespace WpfStudio.App.Features.Api;

/// <summary>
/// Whose sign-in or proxy an editor edits.
/// </summary>
public enum EditorTarget
{
    /// <summary>
    /// One request, which can inherit what its collection chooses.
    /// </summary>
    Request,

    /// <summary>
    /// A collection, which every request in it can inherit from.
    /// </summary>
    Collection,
}
