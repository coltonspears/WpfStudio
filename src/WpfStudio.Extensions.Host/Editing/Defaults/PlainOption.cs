using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// An editor option that extensions can read and set, and that changes nothing in WpfStudio.
/// </summary>
/// <param name="key">What extensions know it by.</param>
/// <param name="value">What it is until one sets it.</param>
internal sealed class PlainOption<T>(EditorOptionKey<T> key, T value) : EditorOptionDefinition<T>
{
    /// <inheritdoc/>
    public override EditorOptionKey<T> Key => key;

    /// <inheritdoc/>
    public override T Default => value;
}
