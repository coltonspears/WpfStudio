using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Parts;

/// <summary>
/// What a part of an extension says about itself: its name, its place among others, and the editors it is for.
/// </summary>
/// <param name="values">What it says, by name.</param>
internal sealed class PartInfo(IDictionary<string, object?> values) : IOrderable
{
    /// <inheritdoc/>
    public string Name => Find("Name") as string ?? "";

    /// <inheritdoc/>
    public IEnumerable<string> Before => All<string>("Before");

    /// <inheritdoc/>
    public IEnumerable<string> After => All<string>("After");

    /// <summary>
    /// The kinds of text it is for.
    /// </summary>
    public IEnumerable<string> Kinds => All<string>("ContentTypes");

    /// <summary>
    /// The uses of editors it is for. Without any it is for all.
    /// </summary>
    public IReadOnlyList<string> Roles => All<string>("TextViewRoles");

    /// <summary>
    /// The kinds of tags it is for.
    /// </summary>
    public IReadOnlyList<Type> Tags => All<Type>("TagTypes");

    /// <summary>
    /// The edge of the editor where it goes.
    /// </summary>
    public string Edge => Find("MarginContainer") as string ?? "";

    /// <summary>
    /// The kinds of data that it takes when they are dropped.
    /// </summary>
    public IReadOnlyList<string> Formats => All<string>("DropFormats");

    /// <summary>
    /// The full name of the class that it turns into something else.
    /// </summary>
    public string From => Find("FromFullName") as string ?? "";

    /// <summary>
    /// The kinds that a kind belongs to.
    /// </summary>
    public IReadOnlyList<string> Bases => All<string>("BaseDefinition");

    /// <summary>
    /// The states of the window of which one has to hold. Without any it is for all.
    /// </summary>
    public IEnumerable<Guid> Contexts => All<string>("UIContextGuid").Select(text => Guid.TryParse(text, out var context) ? context : Guid.Empty);

    /// <summary>
    /// Whether it is for an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    public bool Fits(EditorView view) => Kinds.Any(view.TextBuffer.ContentType.IsOfType) && (Roles.Count == 0 || view.Roles.ContainsAny(Roles));

    private IReadOnlyList<T> All<T>(string name) => Find(name) switch
    {
        T one                  => [one],
        IEnumerable<T> several => [.. several],
        _                      => []
    };

    private object? Find(string name) => values.TryGetValue(name, out var value) ? value : null;
}
