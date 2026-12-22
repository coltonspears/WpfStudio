namespace WpfStudio.Core.Keymap;

/// <summary>A command that already answers to a shortcut, or to its first key: another one, or the command itself through another of its shortcuts.</summary>
/// <param name="CommandId">The command that has the shortcut.</param>
/// <param name="Shortcut">That command's shortcut that collides.</param>
public sealed record ShortcutConflict(string CommandId, Shortcut Shortcut);

/// <summary>
/// Which shortcuts run which command: the defaults (the window's own key bindings and Visual Studio's two-key shortcuts)
/// with the user's changes on top. A change replaces the command's whole list, so removing a default is a change too.
/// Changes for commands this build does not have are kept, unused, so they come back with the command.
/// </summary>
public sealed class ShortcutMap
{
    private readonly List<string> _order = [];
    private readonly Dictionary<string, IReadOnlyList<Shortcut>> _defaults = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<Shortcut>> _overrides = new(StringComparer.Ordinal);

    public ShortcutMap(IEnumerable<KeyValuePair<string, IReadOnlyList<Shortcut>>> defaults, IReadOnlyDictionary<string, IReadOnlyList<Shortcut>>? overrides = null)
    {
        foreach (var (id, shortcuts) in defaults)
        {
            if (_defaults.TryGetValue(id, out var existing))
            {
                _defaults[id] = [.. existing.Concat(shortcuts).Distinct()];
                continue;
            }
            _order.Add(id);
            _defaults[id] = [.. shortcuts.Distinct()];
        }
        if (overrides is not null) foreach (var (id, shortcuts) in overrides) _overrides[id] = [.. shortcuts.Distinct()];
    }

    /// <summary>Every command with a default shortcut, in the order the defaults listed them.</summary>
    public IReadOnlyList<string> Commands => _order;
    public bool Contains(string id) => _defaults.ContainsKey(id);
    public IReadOnlyList<Shortcut> Defaults(string id) => _defaults.TryGetValue(id, out var shortcuts) ? shortcuts : [];
    public IReadOnlyList<Shortcut> Current(string id) => !_defaults.TryGetValue(id, out var defaults) ? [] : _overrides.TryGetValue(id, out var changed) ? changed : defaults;
    public bool IsChanged(string id) => _defaults.ContainsKey(id) && _overrides.ContainsKey(id);
    public bool HasChanges => _overrides.Keys.Any(_defaults.ContainsKey);

    /// <summary>The user's changes, the unused ones included: what keymap.json holds.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Shortcut>> Overrides => new Dictionary<string, IReadOnlyList<Shortcut>>(_overrides, StringComparer.Ordinal);

    /// <summary>Every shortcut in use, with its command.</summary>
    public IEnumerable<KeyValuePair<Shortcut, string>> Bindings() => _order.SelectMany(id => Current(id).Select(shortcut => KeyValuePair.Create(shortcut, id)));

    /// <summary>The command a shortcut runs now, if any.</summary>
    public string? CommandFor(Shortcut shortcut) => _order.FirstOrDefault(id => Current(id).Contains(shortcut));

    public void Set(string id, IEnumerable<Shortcut> shortcuts)
    {
        IReadOnlyList<Shortcut> list = [.. shortcuts.Distinct()];
        if (list.SequenceEqual(Defaults(id)) && _defaults.ContainsKey(id)) _overrides.Remove(id);
        else _overrides[id] = list;
    }

    public void Add(string id, Shortcut shortcut)
    {
        if (!Current(id).Contains(shortcut)) Set(id, [.. Current(id), shortcut]);
    }

    public void Remove(string id, Shortcut shortcut) => Set(id, Current(id).Where(item => item != shortcut));
    public void Reset(string id) => _overrides.Remove(id);
    public void ResetAll() => _overrides.Clear();

    /// <summary>
    /// True when the two cannot both work: the same keys, or a one-key shortcut that is the first key of a two-key one
    /// (the chord would wait for its second key and the one-key shortcut would never run).
    /// </summary>
    public static bool Collide(Shortcut a, Shortcut b) => a == b || (a.IsChord != b.IsChord && a.First == b.First);

    /// <summary>
    /// The shortcuts that would compete with <paramref name="id"/> for <paramref name="shortcut"/>: other commands', and the
    /// command's own other shortcuts that share its first key (its own Ctrl+K, Ctrl+C would swallow a Ctrl+K given to it).
    /// </summary>
    public IReadOnlyList<ShortcutConflict> ConflictsWith(string id, Shortcut shortcut) =>
        [.. _order.SelectMany(other => Current(other).Where(existing => Collide(existing, shortcut) && (other != id || existing != shortcut)).Select(existing => new ShortcutConflict(other, existing)))];

    /// <summary>The conflicts of every shortcut the command has now.</summary>
    public IReadOnlyList<ShortcutConflict> Conflicts(string id) => [.. Current(id).SelectMany(shortcut => ConflictsWith(id, shortcut)).Distinct()];

    /// <summary>Gives the shortcut to <paramref name="id"/>, taking it (and any shortcut it collides with) from the other commands and from the command itself.</summary>
    public void Reassign(string id, Shortcut shortcut)
    {
        foreach (var conflict in ConflictsWith(id, shortcut)) Remove(conflict.CommandId, conflict.Shortcut);
        Add(id, shortcut);
    }
}
