namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Hears of editors that are opened and closed.
/// </summary>
public interface ITextViewOpenClosedListener : ITextViewExtension
{
    Task TextViewOpenedAsync(ITextViewSnapshot textView, CancellationToken cancellationToken);

    Task TextViewClosedAsync(ITextViewSnapshot textView, CancellationToken cancellationToken);
}
