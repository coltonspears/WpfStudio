using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;

namespace WpfStudio.Extensions.Host.Editing.Words;

/// <summary>
/// What the editor itself says about a word, and has therefore drawn already.
/// </summary>
/// <param name="type">The kind of word.</param>
internal sealed class CodeWordTag(IClassificationType type) : ClassificationTag(type);
