using System.ComponentModel;

namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// The entries below a row of Solution Explorer. Announces a change of its properties on the UI thread. <see cref="EntryList"/> is enough
/// for most extensions.
/// </summary>
public interface IEntryList : INotifyPropertyChanged
{
    /// <summary>
    /// Where the entries stand, when the row has others that aren't added.
    /// </summary>
    EntryPlace Place { get; }

    /// <summary>
    /// Whether there are entries. Has to be quick: it is asked before the row is opened.
    /// </summary>
    bool HasEntries { get; }

    /// <summary>
    /// The entries, in their order. Asked for when the row is opened, and each time that a change of this property is announced. An entry
    /// that stays keeps its place in the tree open when it is the same object as before.
    /// </summary>
    IReadOnlyList<ExplorerEntry> Entries { get; }
}
