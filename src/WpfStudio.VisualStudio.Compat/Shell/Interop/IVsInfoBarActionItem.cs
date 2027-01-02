namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A link or button in a message bar.
/// </summary>
public interface IVsInfoBarActionItem : IVsInfoBarTextSpan
{
    new string Text { get; }

    new bool Bold { get; }

    new bool Italic { get; }

    new bool Underline { get; }

    object ActionContext { get; }

    bool IsButton { get; }
}
