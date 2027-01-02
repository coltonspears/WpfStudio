using System.ComponentModel;
using System.Windows;
using Microsoft.Internal.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// An object that a Visual Studio extension hangs into the tree, as an entry of WpfStudio.
/// </summary>
internal sealed class TranslatedEntry : ExplorerEntry
{
    private readonly IEntryWorkshop _workshop;
    private readonly ITreeDisplayItem? _looks;
    private readonly SourceList _below;
    private int _isStale;

    /// <summary>
    /// Creates the entry.
    /// </summary>
    /// <param name="item">The object.</param>
    /// <param name="workshop">Makes the entries below it.</param>
    public TranslatedEntry(object item, IEntryWorkshop workshop)
    {
        Item = item;
        _workshop = workshop;
        _looks = workshop.Try(item, item.LooksOf, null);
        _below = new SourceList(item, place: null, workshop);
        if (item is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged += OnItemChanged;
        }
    }

    /// <summary>
    /// The extension's object.
    /// </summary>
    public object Item { get; }

    /// <inheritdoc/>
    public override string Text => Ask(() => _looks?.Text ?? (Item as IVsHierarchyItem)?.Text ?? Item.ToString(), null) ?? "";

    /// <inheritdoc/>
    public override ContributedIcon? Icon => PictureOf(item => item.IconMoniker);

    /// <inheritdoc/>
    public override ContributedIcon? OpenIcon => PictureOf(item => item.ExpandedIconMoniker) ?? Icon;

    /// <inheritdoc/>
    public override ContributedIcon? StateIcon => PictureOf(item => item.StateIconMoniker);

    /// <inheritdoc/>
    public override string StateText => Ask(() => _looks?.StateToolTipText, null) ?? "";

    /// <inheritdoc/>
    public override object? ToolTip => Ask(() => _looks?.ToolTipContent ?? _looks?.ToolTipText, null);

    /// <inheritdoc/>
    public override bool IsBold => Ask(() => _looks?.FontWeight.ToOpenTypeWeight() >= FontWeights.SemiBold.ToOpenTypeWeight(), otherwise: false);

    /// <inheritdoc/>
    public override bool IsItalic => Ask(() => _looks is { } looks && looks.FontStyle != FontStyles.Normal, otherwise: false);

    /// <inheritdoc/>
    public override bool IsFaint => Ask(() => _looks?.IsCut == true, otherwise: false);

    /// <inheritdoc/>
    public override bool CanOpenOnClick => Ask(() => Item.PatternOf<IInvocationPattern>()?.CanPreview == true, otherwise: false);

    /// <inheritdoc/>
    public override bool CanBeDragged => Ask(() => Item.PatternOf<IDragDropSourcePattern>()?.DragDropSourceController is not null, otherwise: false);

    /// <inheritdoc/>
    public override bool CanTakeDrops => Ask(() => Item.PatternOf<IDragDropTargetPattern>()?.SupportedAreas.HasFlag(DirectionalDropArea.On) == true, otherwise: false);

    /// <inheritdoc/>
    public override IEntryList Below => _below;

    /// <inheritdoc/>
    public override bool Open(EntryOpening opening) => Ask(
        () => Item.PatternOf<IInvocationPattern>()?.InvocationController?.Invoke(
            [Item],
            opening == EntryOpening.Key ? InputSource.Keyboard : InputSource.Mouse,
            preview: opening == EntryOpening.Click) == true,
        otherwise: false);

    /// <inheritdoc/>
    public override bool ShowMenu(ScreenPoint point) => Ask(
        () => Item.PatternOf<IContextMenuPattern>()?.ContextMenuController?.ShowContextMenu([Item], new Point(point.X, point.Y)) == true,
        otherwise: false);

    /// <inheritdoc/>
    public override bool StartDrag() => Ask(() => Item.PatternOf<IDragDropSourcePattern>()?.DragDropSourceController?.DoDragDrop([Item]) == true, otherwise: false);

    /// <inheritdoc/>
    public override void Drag(EntryDragStep step, object arguments)
    {
        if (arguments is DragEventArgs drag && Ask(() => Item.PatternOf<IDragDropTargetPattern>(), null) is { } target)
        {
            Ask(() => Pass(target, step, drag), otherwise: false);
        }
    }

    /// <inheritdoc/>
    public override async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (Ask(() => Item.PatternOf<IRefreshPattern>(), null) is { } pattern)
        {
            using var ending = cancellationToken.Register(pattern.CancelLoad);
            await pattern.RefreshAsync();
        }
    }

    /// <summary>
    /// Asks the extensions again what is below it, because others take part now.
    /// </summary>
    public void Renew() => _below.Renew();

    private static bool Pass(IDragDropTargetPattern target, EntryDragStep step, DragEventArgs drag)
    {
        switch (step)
        {
            case EntryDragStep.Enter:
                target.OnDragEnter(DirectionalDropArea.On, drag);
                break;
            case EntryDragStep.Over:
                target.OnDragOver(DirectionalDropArea.On, drag);
                break;
            case EntryDragStep.Leave:
                target.OnDragLeave(DirectionalDropArea.On, drag);
                break;
            case EntryDragStep.Drop:
                target.OnDrop(DirectionalDropArea.On, drag);
                break;
        }

        return true;
    }

    private T Ask<T>(Func<T> ask, T otherwise) => _workshop.Try(Item, ask, otherwise);

    private ContributedIcon? PictureOf(Func<ITreeDisplayItemWithImages, Microsoft.VisualStudio.Imaging.Interop.ImageMoniker> moniker) =>
        Ask(() => (_looks ?? Item) is ITreeDisplayItemWithImages item ? EntryPictures.Of(moniker(item)) : null, null);

    // Extensions announce changes on any thread, and often several at once.
    private void OnItemChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(IAttachedCollectionSource.Items) or nameof(IAttachedCollectionSource.HasItems)) && Interlocked.Exchange(ref _isStale, 1) == 0)
        {
            _workshop.Later(Announce);
        }
    }

    private void Announce()
    {
        _isStale = 0;
        OnPropertyChanged("");
    }
}
