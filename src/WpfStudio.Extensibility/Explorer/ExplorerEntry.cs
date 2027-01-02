using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// A row that an extension adds to Solution Explorer. Only the text is needed. Its members are called on the UI thread, and a change of a
/// property has to be announced there.
/// </summary>
public abstract class ExplorerEntry : ObservableObject
{
    /// <summary>
    /// What the row says.
    /// </summary>
    public abstract string Text { get; }

    /// <summary>
    /// The picture in front of the text. Without one the row looks like a folder or a file.
    /// </summary>
    public virtual ContributedIcon? Icon => null;

    /// <summary>
    /// The picture while the row is open.
    /// </summary>
    public virtual ContributedIcon? OpenIcon => Icon;

    /// <summary>
    /// A small picture that shows a state, such as a change that isn't committed.
    /// </summary>
    public virtual ContributedIcon? StateIcon => null;

    /// <summary>
    /// What the small picture means.
    /// </summary>
    public virtual string StateText => "";

    /// <summary>
    /// What to show while the pointer rests on the row: a text or a WPF element. Asked for when the row comes into sight.
    /// </summary>
    public virtual object? ToolTip => null;

    /// <summary>
    /// Whether the text is bold.
    /// </summary>
    public virtual bool IsBold => false;

    /// <summary>
    /// Whether the text is slanted.
    /// </summary>
    public virtual bool IsItalic => false;

    /// <summary>
    /// Whether the row is drawn faintly, as for something that has been cut.
    /// </summary>
    public virtual bool IsFaint => false;

    /// <summary>
    /// Whether the row can be opened like a file: a single click shows it, where the user has chosen that for files.
    /// </summary>
    public virtual bool CanOpenOnClick => false;

    /// <summary>
    /// Whether <see cref="StartDrag"/> does something.
    /// </summary>
    public virtual bool CanBeDragged => false;

    /// <summary>
    /// Whether <see cref="Drag"/> does something.
    /// </summary>
    public virtual bool CanTakeDrops => false;

    /// <summary>
    /// The entries below this one. Null when there never are any.
    /// </summary>
    public virtual IEntryList? Below => null;

    /// <summary>
    /// Does what the row is for.
    /// </summary>
    /// <param name="opening">How the user asks for it.</param>
    /// <returns>False when it does nothing, and the row opens or closes instead.</returns>
    public virtual bool Open(EntryOpening opening) => false;

    /// <summary>
    /// Opens the menu of the row. <see cref="IIdeMenus"/> shows one that is made of commands.
    /// </summary>
    /// <param name="point">Where the menu goes.</param>
    /// <returns>False when it has none.</returns>
    public virtual bool ShowMenu(ScreenPoint point) => false;

    /// <summary>
    /// Begins to drag the row, and ends when it has been dropped.
    /// </summary>
    /// <returns>False when it can't be dragged now.</returns>
    public virtual bool StartDrag() => false;

    /// <summary>
    /// Something is dragged over the row, or dropped on it.
    /// </summary>
    /// <param name="step">What happens.</param>
    /// <param name="arguments">The <c>System.Windows.DragEventArgs</c>, in which the row says whether it takes what is dragged.</param>
    public virtual void Drag(EntryDragStep step, object arguments)
    {
    }

    /// <summary>
    /// Reads again what is below the row, because the user reloads the solution.
    /// </summary>
    /// <param name="cancellationToken">Ends it early.</param>
    public virtual Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
