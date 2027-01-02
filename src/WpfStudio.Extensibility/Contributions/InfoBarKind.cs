namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// How serious the message of an info bar is.
/// </summary>
public enum InfoBarKind
{
    /// <summary>
    /// Good to know.
    /// </summary>
    Information,

    /// <summary>
    /// Worth a look.
    /// </summary>
    Warning,

    /// <summary>
    /// Something went wrong.
    /// </summary>
    Error
}
