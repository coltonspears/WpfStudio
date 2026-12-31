namespace WpfStudio.App.Features.Dialogs;

/// <summary>
/// One button of a dialog.
/// </summary>
public sealed record DialogChoice(string Label, DialogAnswer Answer)
{
    /// <summary>
    /// Whether it is what the dialog was opened for, and is filled with the accent colour.
    /// </summary>
    public bool IsAccented { get; init; }

    /// <summary>
    /// Whether it loses something, and has the colour of a warning.
    /// </summary>
    public bool IsDestructive { get; init; }

    /// <summary>
    /// Whether Enter chooses it.
    /// </summary>
    public bool IsDefault { get; init; }

    /// <summary>
    /// Whether the keyboard starts on it. In a dialog that asks for a text it starts there instead.
    /// </summary>
    public bool HasFocus { get; init; }

    /// <summary>
    /// Whether Escape chooses it, as closing the dialog does.
    /// </summary>
    public bool IsCancel { get; init; }

    /// <summary>
    /// The label, which a screen reader reads for the entry that holds the button.
    /// </summary>
    public override string ToString() => Label;
}
