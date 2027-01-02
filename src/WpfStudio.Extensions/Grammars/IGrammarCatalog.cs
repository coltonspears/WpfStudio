using WpfStudio.Extensions.Grammars.Typing;

namespace WpfStudio.Extensions.Grammars;

/// <summary>
/// The languages that extensions bring without any code.
/// </summary>
public interface IGrammarCatalog
{
    /// <summary>
    /// Finds the grammar for a file by its name.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Null when there is none.</returns>
    Grammar? FindFor(string path);

    /// <summary>
    /// Finds a grammar by the name that others use for it.
    /// </summary>
    /// <param name="scope">The name, such as "source.foo".</param>
    /// <returns>Null when there is none.</returns>
    Grammar? Find(string scope);

    /// <summary>
    /// Finds how a language is typed.
    /// </summary>
    /// <param name="language">The name of its grammar or of its kind of text.</param>
    /// <returns>Null when nothing is known.</returns>
    LanguageRules? FindRules(string language);
}
