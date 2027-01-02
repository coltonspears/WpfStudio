using Microsoft.VisualStudio.RpcContracts.RemoteUI;

namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Puts something beside the text of editors.
/// </summary>
public interface ITextViewMarginProvider : ITextViewExtension
{
    [CompileTimeEvaluation]
    TextViewMarginProviderConfiguration TextViewMarginProviderConfiguration { get; }

    Task<IRemoteUserControl> CreateVisualElementAsync(ITextViewSnapshot textView, CancellationToken cancellationToken);
}
