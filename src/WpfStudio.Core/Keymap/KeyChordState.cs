namespace WpfStudio.Core.Keymap;

public enum ChordOutcome
{
    /// <summary>The stroke has nothing to do with a chord: let it through.</summary>
    None,
    /// <summary>The stroke starts a chord: swallow it and wait for the second key.</summary>
    Armed,
    /// <summary>The stroke finished a chord: swallow it and run <see cref="ChordStep.CommandId"/>.</summary>
    Completed,
    /// <summary>A chord was waiting and this stroke does not finish one: the wait ends and the stroke goes through as usual.</summary>
    Cancelled,
    /// <summary>A chord had waited longer than the timeout: it is forgotten and this stroke goes through as usual.</summary>
    TimedOut,
}

/// <param name="Pending">The first stroke when armed; both strokes when completed or cancelled.</param>
public readonly record struct ChordStep(ChordOutcome Outcome, string? CommandId = null, string Pending = "");

/// <summary>
/// The wait between the two keys of a chord. The first stroke of any chord arms it; the next stroke completes the chord
/// it names or cancels the wait. A wait longer than <see cref="Timeout"/> is forgotten, so a Ctrl+K pressed long ago does
/// not turn a later Ctrl+C into "comment". Modifier keys pressed on their own do not end the wait (Ctrl is often let go
/// and pressed again between the keys). Time is passed in, so the machine is the same in tests and in the window.
/// </summary>
public sealed class KeyChordState
{
    private Dictionary<KeyStroke, Dictionary<KeyStroke, string>> _chords = [];
    private KeyStroke? _armed;
    private long _armedAt;

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(4);
    public TimeSpan Timeout { get; set; } = DefaultTimeout;

    /// <summary>The first stroke waiting for its second, if any.</summary>
    public KeyStroke? Armed => _armed;

    /// <summary>Replaces the chords this answers to. Single-stroke shortcuts are ignored: key bindings handle those.</summary>
    public void SetChords(IEnumerable<KeyValuePair<Shortcut, string>> shortcuts)
    {
        var chords = new Dictionary<KeyStroke, Dictionary<KeyStroke, string>>();
        foreach (var (shortcut, id) in shortcuts)
        {
            if (shortcut.Second is not { } second) continue;
            if (!chords.TryGetValue(shortcut.First, out var seconds)) chords[shortcut.First] = seconds = [];
            seconds.TryAdd(second, id);
        }
        _chords = chords;
        _armed = null;
    }

    public bool StartsChord(KeyStroke stroke) => _chords.ContainsKey(stroke);

    /// <summary>Ends any wait, for example when the window loses focus.</summary>
    public void Reset() => _armed = null;

    /// <param name="mayStart">False where the first key keeps its own meaning (a text box, the terminal): no chord starts there.</param>
    /// <param name="isRepeat">A key held down repeats; a repeat never starts a chord.</param>
    /// <param name="nowMilliseconds">A monotonic clock, such as Environment.TickCount64.</param>
    public ChordStep Press(KeyStroke stroke, long nowMilliseconds, bool mayStart = true, bool isRepeat = false)
    {
        if (stroke.IsModifierKey) return new(ChordOutcome.None);
        bool timedOut = false;
        if (_armed is { } first)
        {
            _armed = null;
            if (nowMilliseconds - _armedAt <= (long)Timeout.TotalMilliseconds)
            {
                if (_chords.TryGetValue(first, out var seconds) && seconds.TryGetValue(stroke, out var id))
                    return new(ChordOutcome.Completed, id, new Shortcut(first, stroke).ToString());
                return new(ChordOutcome.Cancelled, null, new Shortcut(first, stroke).ToString());
            }
            timedOut = true;
        }
        if (!mayStart || isRepeat || !_chords.ContainsKey(stroke)) return new(timedOut ? ChordOutcome.TimedOut : ChordOutcome.None);
        _armed = stroke;
        _armedAt = nowMilliseconds;
        return new(ChordOutcome.Armed, null, stroke.ToString());
    }
}
