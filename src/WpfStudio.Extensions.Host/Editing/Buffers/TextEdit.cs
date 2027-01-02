namespace WpfStudio.Extensions.Host.Editing.Buffers;

/// <summary>
/// A change of a text.
/// </summary>
/// <param name="Start">Where it begins.</param>
/// <param name="Length">How much text goes.</param>
/// <param name="Text">What comes in its place.</param>
internal sealed record TextEdit(int Start, int Length, string Text)
{
    /// <summary>
    /// How much longer the text becomes.
    /// </summary>
    public int Growth => Text.Length - Length;
}
