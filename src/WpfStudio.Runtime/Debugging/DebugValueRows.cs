using System.Collections.ObjectModel;

namespace WpfStudio.Runtime.Debugging;

/// <summary>
/// Shows values that were read again in the rows that are there. Rows are told apart by name, so that while stepping through a method a
/// list keeps its place, its selection and what is open in it.
/// </summary>
internal static class DebugValueRows
{
    public static void Show(ObservableCollection<DebugVariableViewModel> rows, IReadOnlyList<DebugVariableViewModel> values)
    {
        for (int index = 0; index < values.Count; index++) Put(rows, index, values[index]);
        Trim(rows, values.Count);
    }

    /// <summary>Makes the row at <paramref name="index"/> the one for <paramref name="value"/>.</summary>
    public static void Put(ObservableCollection<DebugVariableViewModel> rows, int index, DebugVariableViewModel value)
    {
        int found = index;
        while (found < rows.Count && rows[found].Name != value.Name) found++;
        if (found >= rows.Count)
        {
            rows.Insert(index, value);
            return;
        }
        if (found != index) rows.Move(found, index);
        rows[index].Become(value);
    }

    public static void Trim(ObservableCollection<DebugVariableViewModel> rows, int count)
    {
        while (rows.Count > count) rows.RemoveAt(rows.Count - 1);
    }
}
