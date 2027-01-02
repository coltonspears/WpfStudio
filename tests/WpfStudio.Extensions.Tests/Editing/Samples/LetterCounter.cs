using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.CodeLens;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Counts letters for <see cref="LetterLens"/>.
/// </summary>
[Export(typeof(ICodeLensCallbackListener))]
[ContentType("CSharp")]
internal sealed class LetterCounter : ICodeLensCallbackListener
{
    /// <summary>
    /// Counts the letters of a name.
    /// </summary>
    /// <param name="name">The name.</param>
    public int CountLetters(string name) => name.Count(char.IsLetter);
}
