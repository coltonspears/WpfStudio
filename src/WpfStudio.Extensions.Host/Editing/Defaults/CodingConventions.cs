using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// The editor option in which extensions find what the <c>.editorconfig</c> files say about a file.
/// </summary>
[Export(typeof(EditorOptionDefinition))]
internal sealed class CodingConventions : EditorOptionDefinition<IReadOnlyDictionary<string, object>>
{
    /// <summary>
    /// The name that extensions know the option by.
    /// </summary>
    public static readonly EditorOptionKey<IReadOnlyDictionary<string, object>> OptionId = new("CodingConventionsSnapshot");

    private static readonly IReadOnlyDictionary<string, object> None = new Dictionary<string, object>();

    /// <inheritdoc/>
    public override EditorOptionKey<IReadOnlyDictionary<string, object>> Key => OptionId;

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, object> Default => None;
}
