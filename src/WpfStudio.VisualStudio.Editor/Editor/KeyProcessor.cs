using System.Windows.Input;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Handles the keys of an editor.
/// </summary>
public abstract class KeyProcessor
{
    /// <summary>
    /// It also wants keys that something else has handled.
    /// </summary>
    public virtual bool IsInterestedInHandledEvents => false;

    /// <summary>
    /// A key is pressed, before the editor handles it.
    /// </summary>
    public virtual void PreviewKeyDown(KeyEventArgs args)
    {
    }

    /// <summary>
    /// A key is pressed.
    /// </summary>
    public virtual void KeyDown(KeyEventArgs args)
    {
    }

    /// <summary>
    /// A key is released, before the editor handles it.
    /// </summary>
    public virtual void PreviewKeyUp(KeyEventArgs args)
    {
    }

    /// <summary>
    /// A key is released.
    /// </summary>
    public virtual void KeyUp(KeyEventArgs args)
    {
    }

    /// <summary>
    /// Text begins to be composed, before the editor handles it.
    /// </summary>
    public virtual void PreviewTextInputStart(TextCompositionEventArgs args)
    {
    }

    /// <summary>
    /// Text begins to be composed.
    /// </summary>
    public virtual void TextInputStart(TextCompositionEventArgs args)
    {
    }

    /// <summary>
    /// Text is typed, before the editor handles it.
    /// </summary>
    public virtual void PreviewTextInput(TextCompositionEventArgs args)
    {
    }

    /// <summary>
    /// Text is typed.
    /// </summary>
    public virtual void TextInput(TextCompositionEventArgs args)
    {
    }

    /// <summary>
    /// Text is being composed, before the editor handles it.
    /// </summary>
    public virtual void PreviewTextInputUpdate(TextCompositionEventArgs args)
    {
    }

    /// <summary>
    /// Text is being composed.
    /// </summary>
    public virtual void TextInputUpdate(TextCompositionEventArgs args)
    {
    }
}
