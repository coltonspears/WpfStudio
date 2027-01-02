namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Something that an extension adds to editors.
/// </summary>
public interface ITextViewExtension
{
    [CompileTimeEvaluation]
    TextViewExtensionConfiguration TextViewExtensionConfiguration { get; }
}
