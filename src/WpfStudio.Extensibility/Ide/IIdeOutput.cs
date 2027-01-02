namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// The Output pane, as extensions write to it. Every member can be called from any thread.
/// </summary>
public interface IIdeOutput
{
    /// <summary>
    /// Adds text to one of the named outputs, which is made when it is first written to.
    /// </summary>
    /// <param name="name">The output's name.</param>
    /// <param name="text">The text, with its own line breaks.</param>
    void Write(string name, string text);

    /// <summary>
    /// Empties a named output.
    /// </summary>
    /// <param name="name">The output's name.</param>
    void Clear(string name);

    /// <summary>
    /// Brings the Output pane to the front with a named output in it.
    /// </summary>
    /// <param name="name">The output's name.</param>
    void Show(string name);
}
