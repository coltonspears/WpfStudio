using System.ComponentModel;

namespace TodoExtension;

/// <summary>
/// What the user can choose. WpfStudio draws the page for it and keeps the values.
/// </summary>
public sealed class TodoSettings
{
    /// <summary>
    /// The words that a comment begins with.
    /// </summary>
    [DisplayName("Words")]
    [Description("The words that mark a comment as something to do, with commas between them.")]
    public string Words { get; set; } = "TODO, FIXME";
}
