namespace Microsoft.VisualStudio.RpcContracts.Notifications;

/// <summary>
/// What a dialog looks like.
/// </summary>
public record DialogOption
{
    public DialogOption(DialogButton buttons, DialogResult defaultButton)
    {
        Buttons = buttons;
        DefaultButton = defaultButton;
    }

    public static DialogOption Close => new(DialogButton.Close, DialogResult.Close);

    public static DialogOption OK => new(DialogButton.OK, DialogResult.OK);

    public static DialogOption OKCancel => new(DialogButton.OKCancel, DialogResult.OK);

    public DialogButton Buttons { get; }

    public DialogResult DefaultButton { get; }
}
