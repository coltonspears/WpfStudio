using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// Underlines in the open editors what extensions found in them.
/// </summary>
public sealed class EditorProblems : ObservableRecipient, IRecipient<ExtensionProblemsChangedMessage>, IRecipient<DocumentChangedMessage>
{
    private readonly IIdeDocuments _documents;
    private readonly ExtensionProblems _problems;

    /// <summary>
    /// Creates the class. It does nothing before <see cref="Start"/>.
    /// </summary>
    /// <param name="documents">The open editors.</param>
    /// <param name="problems">What extensions found.</param>
    /// <param name="messenger">Tells of changes.</param>
    public EditorProblems(IIdeDocuments documents, ExtensionProblems problems, IMessenger messenger)
        : base(messenger)
    {
        _documents = documents;
        _problems = problems;
    }

    /// <summary>
    /// Begins to follow the problems.
    /// </summary>
    public void Start() => IsActive = true;

    /// <inheritdoc/>
    public void Receive(ExtensionProblemsChangedMessage message)
    {
        foreach (var document in _documents.Open.OfType<IdeDocument>())
        {
            Show(document);
        }
    }

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        if (message is { Change: DocumentChange.Opened, Document: IdeDocument document })
        {
            Show(document);
        }
    }

    private void Show(IdeDocument document)
    {
        var found = _problems.All
            .Where(problem => problem is { Length: > 0, Path: { } path } && Path.GetFullPath(path).Equals(document.Path, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (!found.SequenceEqual(document.Editor.OfferedDiagnostics))
        {
            document.Editor.OfferedDiagnostics.ReplaceAll(found);
        }
    }
}
