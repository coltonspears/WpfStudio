namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A button in a message bar.
/// </summary>
public class InfoBarButton : InfoBarActionItem
{
    public InfoBarButton(string text, object actionContext = null)
        : base(text, actionContext)
    {
    }

    public override bool IsButton => true;
}
