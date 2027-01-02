namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Hears of changes in editors.
/// </summary>
public interface ITextViewChangedListener : ITextViewExtension
{
    Task TextViewChangedAsync(TextViewChangedArgs args, CancellationToken cancellationToken);
}
