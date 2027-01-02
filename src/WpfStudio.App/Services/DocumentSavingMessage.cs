using WpfStudio.Core.Documents;

namespace WpfStudio.App.Services;

/// <summary>
/// A document is about to be written to disk. What a recipient changes in its text is written too.
/// </summary>
/// <param name="Document">The document.</param>
public sealed record DocumentSavingMessage(DocumentState Document);
