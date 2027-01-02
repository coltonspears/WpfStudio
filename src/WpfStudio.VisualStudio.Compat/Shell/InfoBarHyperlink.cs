namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A link in a message bar.
/// </summary>
public class InfoBarHyperlink : InfoBarActionItem
{
    public InfoBarHyperlink(string text, object actionContext = null)
        : base(text, actionContext)
    {
    }

    public override bool IsButton => false;
}
