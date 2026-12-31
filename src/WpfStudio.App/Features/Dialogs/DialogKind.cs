namespace WpfStudio.App.Features.Dialogs;

/// <summary>
/// What a dialog is about, which its picture and colour show.
/// </summary>
public enum DialogKind
{
    /// <summary>
    /// It asks for a decision or a name.
    /// </summary>
    Question,

    /// <summary>
    /// It asks before something is lost.
    /// </summary>
    Warning,

    /// <summary>
    /// It says that something failed.
    /// </summary>
    Error
}
