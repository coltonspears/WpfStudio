using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Languages.Lenses;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// What extensions say about the declarations in an editor, and what they tell after a click.
/// </summary>
/// <param name="editor">The editor.</param>
internal sealed class OfferedLenses(EditorSurface editor)
{
    private readonly Popup _popup = new()
    {
        StaysOpen = false,
        AllowsTransparency = true,
        Placement = PlacementMode.Bottom,
        PopupAnimation = PopupAnimation.Fade
    };

    private CancellationTokenSource _search = new();

    /// <summary>
    /// Asks extensions about declarations.
    /// </summary>
    /// <param name="entries">The declarations.</param>
    /// <returns>What they say, by the place of the declaration's name. Null when nobody waits for it any more.</returns>
    public async Task<ILookup<int, ElementLens>?> FindAsync(IReadOnlyList<CodeLensEntry> entries)
    {
        Stop();
        if (editor.ViewModel is not { CodeHelp: { } help, ShowCodeLens: true } file || entries.Count == 0)
        {
            return null;
        }

        var token = _search.Token;
        var elements = CodeElements.Find(editor.Text, entries);
        var positions = entries
            .Zip(elements, (entry, element) => KeyValuePair.Create(element, entry.Position))
            .DistinctBy(pair => pair.Key)
            .ToDictionary();
        try
        {
            var found = await help.FindLensesAsync(file.State.Path, elements, token);

            return token.IsCancellationRequested ? null : found.ToLookup(lens => positions.GetValueOrDefault(lens.Element, -1));
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Nobody waits for answers any more.
    /// </summary>
    public void Stop()
    {
        _search.Cancel();
        _search.Dispose();
        _search = new CancellationTokenSource();
        Close();
    }

    /// <summary>
    /// Closes what shows after a click.
    /// </summary>
    public void Close() => _popup.IsOpen = false;

    /// <summary>
    /// Shows what an extension tells about a declaration.
    /// </summary>
    /// <param name="lens">What it said so far.</param>
    /// <param name="anchor">The text that was clicked.</param>
    public async Task ShowAsync(ElementLens lens, FrameworkElement anchor)
    {
        var view = editor.TextArea.TextView;
        if (!anchor.IsDescendantOf(view))
        {
            return;
        }

        // The row may be drawn again while the extension thinks, so its place is taken now.
        var place = anchor.TransformToAncestor(view).TransformBounds(new Rect(anchor.RenderSize));
        var details = await TellAsync(lens, _search.Token);
        if (details is null or { Entries.Count: 0, Drawings.Count: 0, Commands.Count: 0 })
        {
            return;
        }

        _popup.Child = new LensDetailsView
        {
            DataContext = LensDetailsCard.Create(lens.Element.Description, details, Close)
        };
        _popup.PlacementTarget = view;
        _popup.PlacementRectangle = place;

        // Opened while the button is still down, it would close again with the release.
        await editor.Dispatcher.InvokeAsync(() => _popup.IsOpen = true, DispatcherPriority.Input);
    }

    private static async Task<LensDetails?> TellAsync(ElementLens lens, CancellationToken cancellationToken = default)
    {
        try
        {
            return await lens.DescribeAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }
}
