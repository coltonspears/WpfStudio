namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A page of an extension's settings, drawn with WPF.
/// </summary>
public abstract class UIElementDialogPage : DialogPage
{
    protected abstract System.Windows.UIElement Child { get; }

    internal System.Windows.UIElement ChildCore => Child;
}
