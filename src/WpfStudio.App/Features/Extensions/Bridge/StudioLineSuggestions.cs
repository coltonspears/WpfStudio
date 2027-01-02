using WpfStudio.Bridge.Code;
using WpfStudio.CodeAssist;
using WpfStudio.Extensions.Host.Studio;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// Code Assist's suggestions, for extensions.
/// </summary>
/// <param name="assist">Code Assist.</param>
/// <param name="helpers">Takes those that suggest lines too.</param>
internal sealed class StudioLineSuggestions(CodeAssistEngine assist, ICodeHelperTable helpers) : ILineSuggestions
{
    private const string CSharp = ".cs";

    /// <inheritdoc/>
    public Task<string?> SuggestAsync(LineBeingTyped line, CancellationToken cancellationToken = default) =>
        assist.SuggestsLines && line.Path.EndsWith(CSharp, StringComparison.OrdinalIgnoreCase)
            ? assist.SuggestLineAsync(line.Text, line.Caret, cancellationToken)
            : Task.FromResult<string?>(null);

    /// <inheritdoc/>
    public IDisposable Add(ILineSuggester suggester) => helpers.Add(suggester);
}
