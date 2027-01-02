using System.Collections;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// What an editor is used for.
/// </summary>
/// <param name="roles">The names of its uses.</param>
internal sealed class RoleSet(params IEnumerable<string> roles) : ITextViewRoleSet
{
    private readonly HashSet<string> _roles = new(roles, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The roles of an editor in a tab.
    /// </summary>
    public static RoleSet Document { get; } = new(
        PredefinedTextViewRoles.Analyzable,
        PredefinedTextViewRoles.Debuggable,
        PredefinedTextViewRoles.Document,
        PredefinedTextViewRoles.Editable,
        PredefinedTextViewRoles.Interactive,
        PredefinedTextViewRoles.PrimaryDocument,
        PredefinedTextViewRoles.Structured,
        PredefinedTextViewRoles.Zoomable);

    /// <summary>
    /// The roles of an editor for which an extension names none.
    /// </summary>
    public static RoleSet Usual { get; } = new(
        PredefinedTextViewRoles.Analyzable,
        PredefinedTextViewRoles.Document,
        PredefinedTextViewRoles.Editable,
        PredefinedTextViewRoles.Interactive,
        PredefinedTextViewRoles.Structured,
        PredefinedTextViewRoles.Zoomable);

    /// <inheritdoc/>
    public bool Contains(string textViewRole) => _roles.Contains(textViewRole);

    /// <inheritdoc/>
    public bool ContainsAll(IEnumerable<string> textViewRoles) => textViewRoles.All(_roles.Contains);

    /// <inheritdoc/>
    public bool ContainsAny(IEnumerable<string> textViewRoles) => textViewRoles.Any(_roles.Contains);

    /// <inheritdoc/>
    public ITextViewRoleSet UnionWith(ITextViewRoleSet roleSet) => new RoleSet(_roles.Union(roleSet));

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator() => _roles.GetEnumerator();

    /// <inheritdoc/>
    public override string ToString() => string.Join(',', _roles);

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
