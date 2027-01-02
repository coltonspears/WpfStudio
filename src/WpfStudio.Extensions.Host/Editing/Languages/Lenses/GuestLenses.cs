using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Language.CodeLens.Remoting;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensions.Host.Editing.Views;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lenses;

/// <summary>
/// What extensions say about the declarations in one editor. An extension follows a declaration for as long as there is one with its
/// name, and is asked again only after it has said so itself or the declaration has changed.
/// </summary>
internal sealed class GuestLenses
{
    private readonly EditorView _view;
    private readonly string _path;
    private readonly LensServices _services;
    private readonly IReadOnlyList<IAsyncCodeLensDataPointProvider> _providers;
    private Dictionary<LensKey, GuestLens> _lenses = [];

    /// <summary>
    /// Finds the extensions for it.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="path">The file in it.</param>
    /// <param name="services">What it takes.</param>
    public GuestLenses(EditorView view, string path, LensServices services)
    {
        _view = view;
        _path = path;
        _services = services;
        _providers = services.Guests.Make(services.Providers, view, provider => provider);
        view.Closed += OnClosed;
    }

    /// <summary>
    /// Finds what they say.
    /// </summary>
    /// <param name="elements">The declarations.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public async Task<IReadOnlyList<ElementLens>> FindAsync(IReadOnlyList<CodeElement> elements, CancellationToken cancellationToken = default)
    {
        if (_providers.Count == 0)
        {
            return [];
        }

        var text = _view.TextSnapshot.GetText();
        var project = _services.Projects.OwnerOf(_path)?.Id ?? Guid.Empty;
        var known = _lenses;
        Dictionary<LensKey, GuestLens> current = [];
        List<Task<ElementLens?>> searches = [];
        foreach (var element in elements.Where(element => element.Start >= 0 && element.Start + element.Length <= text.Length))
        {
            foreach (var provider in _providers)
            {
                var key = KeyOf(provider, element, current);
                var lens = known.GetValueOrDefault(key) ?? new GuestLens(provider, _path, project, _services.Guard, OnChangedAsync);
                current.Add(key, lens);
                searches.Add(AskAsync(lens, element, text.Substring(element.Start, element.Length), cancellationToken));
            }
        }

        _lenses = current;
        foreach (var gone in known.Where(pair => !current.ContainsKey(pair.Key)))
        {
            gone.Value.Dispose();
        }

        return [.. (await Task.WhenAll(searches)).OfType<ElementLens>()];
    }

    // Declarations can share a name, as the forms of a method do.
    private static LensKey KeyOf(IAsyncCodeLensDataPointProvider provider, CodeElement element, Dictionary<LensKey, GuestLens> taken)
    {
        var key = new LensKey(provider, element.Description, element.Kind, 0);
        while (taken.ContainsKey(key))
        {
            key = key with { Number = key.Number + 1 };
        }

        return key;
    }

    private async Task<ElementLens?> AskAsync(GuestLens lens, CodeElement element, string code, CancellationToken cancellationToken = default)
    {
        // In Visual Studio these extensions are in a process of their own, so that they don't mind how long they take.
        var said = await Task.Run(() => lens.AskAsync(element, code, cancellationToken), cancellationToken);
        if (said is null || string.IsNullOrEmpty(said.Description))
        {
            return null;
        }

        return new ElementLens(element, said.Description, token => DescribeAsync(lens, element, token))
        {
            ToolTip = said.TooltipText
        };
    }

    private async Task<LensDetails?> DescribeAsync(GuestLens lens, CodeElement element, CancellationToken cancellationToken = default)
    {
        var details = await Task.Run(() => lens.DescribeAsync(element, cancellationToken), cancellationToken);

        return details is null ? null : new DetailsTranslator(_view, _services).Translate(details);
    }

    private async Task OnChangedAsync()
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
        _services.Messenger.Send(new LensesChangedMessage(_path));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        foreach (var lens in _lenses.Values)
        {
            lens.Dispose();
        }

        _lenses = [];
    }

    private sealed record LensKey(IAsyncCodeLensDataPointProvider Provider, string Description, CodeElementKind Kind, int Number);
}
