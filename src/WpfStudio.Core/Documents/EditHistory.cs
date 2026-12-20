namespace WpfStudio.Core.Documents;

/// <summary>
/// The places text was last changed in, newest first, for going back to where one was working. Edits close together are one
/// place, so a paragraph of typing is one step and not one for every letter.
/// </summary>
public sealed class EditHistory(int capacity = 50)
{
    private const int SamePlaceLines = 5;
    private readonly List<NavigationLocation> _edits = [];
    private int _returned = -1;

    public int Count => _edits.Count;

    public void Record(NavigationLocation edit)
    {
        _returned = -1;
        _edits.RemoveAll(earlier => IsNear(earlier, edit));
        _edits.Insert(0, edit);
        if (_edits.Count > capacity) _edits.RemoveAt(_edits.Count - 1);
    }

    /// <summary>The last edit, or the one before it when that is where the caret already is; repeated calls go further back and then start over.</summary>
    public NavigationLocation? Previous(NavigationLocation? current)
    {
        if (_edits.Count == 0) return null;
        // Having moved away since the last step, the newest edit is the one wanted again.
        bool stepping = _returned >= 0 && current is not null && IsNear(_edits[_returned], current);
        int next = stepping ? (_returned + 1) % _edits.Count : 0;
        if (!stepping && current is not null && _edits.Count > 1 && IsNear(_edits[0], current)) next = 1;
        _returned = next;
        return _edits[next];
    }

    /// <summary>Forgets the edits in a file that is gone.</summary>
    public void Forget(string path)
    {
        _edits.RemoveAll(edit => edit.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        _returned = -1;
    }

    private static bool IsNear(NavigationLocation first, NavigationLocation second) =>
        first.Path.Equals(second.Path, StringComparison.OrdinalIgnoreCase) && Math.Abs(first.Line - second.Line) <= SamePlaceLines;
}
