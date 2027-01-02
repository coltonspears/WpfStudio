namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// How an item of a tree looks.
/// </summary>
public interface ITreeDisplayItem
{
    string Text { get; }

    string ToolTipText { get; }

    object ToolTipContent { get; }

    string StateToolTipText { get; }

    System.Windows.FontStyle FontStyle { get; }

    System.Windows.FontWeight FontWeight { get; }

    bool IsCut { get; }
}
