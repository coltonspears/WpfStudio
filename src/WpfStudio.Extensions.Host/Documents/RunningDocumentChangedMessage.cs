using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// Sent when something happened to an open file, while the file still has its entry.
/// </summary>
/// <param name="Document">The file's entry.</param>
/// <param name="Change">What happened.</param>
internal sealed record RunningDocumentChangedMessage(RunningDocument Document, DocumentChange Change);
