using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensibility.Languages.Regions;

namespace WpfStudio.Shell.Tests.Languages;

/// <summary>
/// An extension that knows what a test tells it.
/// </summary>
internal sealed class ScriptedLanguage : INavigationHelper, IRewriteHelper, ICommandHelper, IRegionHelper, IHoverHelper, ILensHelper
{
    /// <summary>
    /// Where symbols are declared.
    /// </summary>
    public List<CodeLocation> Definitions { get; } = [];

    /// <summary>
    /// Where symbols are used.
    /// </summary>
    public List<CodeLocation> Uses { get; } = [];

    /// <summary>
    /// What lays the code out. Null when it doesn't know how.
    /// </summary>
    public IReadOnlyList<DocumentEdit>? Layout { get; set; }

    /// <summary>
    /// What gives a symbol another name.
    /// </summary>
    public Func<string, IReadOnlyList<FileEdits>>? Renaming { get; set; }

    /// <summary>
    /// What happens while it works out a layout or a renaming.
    /// </summary>
    public Action Meanwhile { get; set; } = () => { };

    /// <summary>
    /// The commands it does itself.
    /// </summary>
    public HashSet<CodeCommand> Own { get; } = [];

    /// <summary>
    /// The commands it has done.
    /// </summary>
    public List<CodeCommand> Done { get; } = [];

    /// <summary>
    /// What can be folded.
    /// </summary>
    public List<CodeRegion> Regions { get; } = [];

    /// <summary>
    /// What it says about a place.
    /// </summary>
    public Func<Task<IReadOnlyList<object>>> Describe { get; set; } = () => Task.FromResult<IReadOnlyList<object>>([]);

    /// <summary>
    /// What it says above a declaration. Null for nothing.
    /// </summary>
    public Func<CodeElement, string?> Say { get; set; } = _ => null;

    /// <summary>
    /// The places it has been asked about.
    /// </summary>
    public List<CodePlace> Asked { get; } = [];

    /// <summary>
    /// Only this one.
    /// </summary>
    public CodeHelpers Alone => new([], [this], [], [], [this], [this], [this], [this], [this], []);

    /// <inheritdoc/>
    public Task<IReadOnlyList<CodeLocation>> FindDefinitionsAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        Asked.Add(place);

        return Task.FromResult<IReadOnlyList<CodeLocation>>(Definitions);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<CodeLocation>> FindUsesAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        Asked.Add(place);

        return Task.FromResult<IReadOnlyList<CodeLocation>>(Uses);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<DocumentEdit>?> FormatAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        Asked.Add(place);
        Meanwhile();

        return Task.FromResult(Layout);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<FileEdits>?> RenameAsync(CodePlace place, string name, CancellationToken cancellationToken = default)
    {
        Asked.Add(place);
        Meanwhile();

        return Task.FromResult(Renaming?.Invoke(name));
    }

    /// <inheritdoc/>
    public bool TryRun(string path, CodeCommand command)
    {
        if (!Own.Contains(command))
        {
            return false;
        }

        Done.Add(command);

        return true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<CodeRegion> Find(string path) => Regions;

    /// <inheritdoc/>
    public Task<IReadOnlyList<object>> DescribeAsync(CodePlace place, CancellationToken cancellationToken = default) => Describe();

    /// <inheritdoc/>
    public Task<IReadOnlyList<ElementLens>> FindAsync(string path, IReadOnlyList<CodeElement> elements, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ElementLens>>(
    [
        .. elements
            .Where(element => Say(element) is not null)
            .Select(element => new ElementLens(element, Say(element) ?? "", _ => Task.FromResult<LensDetails?>(null)))
    ]);
}
