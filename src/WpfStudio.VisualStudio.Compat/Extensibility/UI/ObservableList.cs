using System.Collections.ObjectModel;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// A list that windows show and that any thread can change.
/// </summary>
/// <typeparam name="T">What it holds.</typeparam>
public class ObservableList<T> : ObservableCollection<T>
{
    public ObservableList()
    {
    }

    public ObservableList(IEnumerable<T> collection)
        : base(collection)
    {
    }

    public ObservableList(List<T> list)
        : base(list)
    {
    }

    public void AddRange(IEnumerable<T> collection) => InsertRange(Count, collection);

    public void AddRange(IList<T> collection) => InsertRange(Count, collection);

    public void InsertRange(int index, IList<T> collection) => InsertRange(index, (IEnumerable<T>)collection);

    public void InsertRange(int index, IEnumerable<T> collection)
    {
        foreach (var item in collection.ToList())
        {
            Insert(index, item);
            index++;
        }
    }

    public void RemoveRange(int index, int count)
    {
        for (var removed = 0; removed < count; removed++)
        {
            RemoveAt(index);
        }
    }

    protected override void InsertItem(int index, T item) => UiThread.Run(() => base.InsertItem(index, item));

    protected override void SetItem(int index, T item) => UiThread.Run(() => base.SetItem(index, item));

    protected override void MoveItem(int oldIndex, int newIndex) => UiThread.Run(() => base.MoveItem(oldIndex, newIndex));

    protected override void RemoveItem(int index) => UiThread.Run(() => base.RemoveItem(index));

    protected override void ClearItems() => UiThread.Run(base.ClearItems);
}
