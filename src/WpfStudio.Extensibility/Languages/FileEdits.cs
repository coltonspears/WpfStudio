using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// What changes in one file.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Edits">The changes. Their places are those of the text before any of them.</param>
public sealed record FileEdits(string Path, IReadOnlyList<DocumentEdit> Edits);
