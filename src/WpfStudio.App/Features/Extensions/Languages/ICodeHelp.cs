using WpfStudio.Bridge.Code;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensibility.Languages.Signatures;

namespace WpfStudio.App.Features.Extensions.Languages;

/// <summary>
/// What extensions know about the code in an editor. Every question finds nothing until extensions run, and one that fails only leaves
/// its own answer out. All members are called on the UI thread.
/// </summary>
public interface ICodeHelp
{
    /// <summary>
    /// Whether the list of entries opens by itself after a character.
    /// </summary>
    /// <param name="place">The place after the character.</param>
    /// <param name="typed">The character.</param>
    bool BeginsList(CodePlace place, char typed);

    /// <summary>
    /// Finds what could be typed. When the search is stopped, the answers that are there by then count.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="typed">The character that opens the list. Null when the user asks for it.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<CompletionOffer>> CompleteAsync(CodePlace place, char? typed, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds what to say about the code under the pointer.
    /// </summary>
    /// <param name="place">The place under the pointer.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>Texts, <see cref="MarkdownText"/>s and elements of the window.</returns>
    Task<IReadOnlyList<object>> DescribeAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the parameters of a call show by themselves after a character.
    /// </summary>
    /// <param name="place">The place after the character.</param>
    /// <param name="typed">The character.</param>
    bool BeginsSignatures(CodePlace place, char typed);

    /// <summary>
    /// Finds the ways to write the call around a place.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>Null when nobody knows a call there.</returns>
    Task<CallSignatures?> FindSignaturesAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds the most important kind of change that can be made to the code at a place.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>Null when there is none.</returns>
    Task<CodeActionKind?> ProbeActionsAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds the changes that can be made to the code at a place.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<CodeAction>> FindActionsAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// The parts of a file that can be folded, as far as they are known now.
    /// </summary>
    /// <param name="path">The file.</param>
    IReadOnlyList<CodeRegion> FindRegions(string path);

    /// <summary>
    /// Finds what is said above declarations.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="elements">Its declarations.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<ElementLens>> FindLensesAsync(string path, IReadOnlyList<CodeElement> elements, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tells somebody from now on when extensions know something else. Whoever listens isn't kept alive by it.
    /// </summary>
    /// <param name="listener">Who wants to know.</param>
    void Follow(ICodeHelpListener listener);

    /// <summary>
    /// Finds where the symbol at a place is declared.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<CodeLocation>> FindDefinitionsAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds where the symbol at a place is used.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<CodeLocation>> FindUsesAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lays out a file, or what is selected of it.
    /// </summary>
    /// <param name="place">The file and its selection.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What to change. Null when nobody knows how.</returns>
    Task<IReadOnlyList<DocumentEdit>?> FormatAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Renames the symbol at a place wherever it is used.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What to change. Null when nobody knows how.</returns>
    Task<IReadOnlyList<FileEdits>?> RenameAsync(CodePlace place, string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether anybody has ideas how lines of a file go on.
    /// </summary>
    /// <param name="path">The file.</param>
    bool SuggestsLines(string path);

    /// <summary>
    /// Finds how the line being typed goes on.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>Null when nobody knows.</returns>
    Task<string?> SuggestLineAsync(LineBeingTyped line, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lets extensions do a command in their own way.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="command">The command.</param>
    /// <returns>False when none of them has anything for it, so that WpfStudio does it.</returns>
    bool TryRun(string path, CodeCommand command);
}
