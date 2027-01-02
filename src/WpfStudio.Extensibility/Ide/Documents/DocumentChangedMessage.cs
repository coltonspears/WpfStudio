namespace WpfStudio.Extensibility.Ide.Documents;

/// <summary>
/// Sent when something happened to an open document.
/// </summary>
/// <param name="Document">The document.</param>
/// <param name="Change">What happened.</param>
public sealed record DocumentChangedMessage(IIdeDocument Document, DocumentChange Change);
