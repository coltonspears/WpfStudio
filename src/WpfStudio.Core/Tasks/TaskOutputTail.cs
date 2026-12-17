namespace WpfStudio.Core.Tasks;

/// <summary>
/// The last lines a task wrote to its terminal, as plain text, kept so that an agent can ask how the task is going without reading
/// the terminal's screen. Only the newest lines are kept. Written from the terminal's reader thread, read from any thread.
/// </summary>
public sealed class TaskOutputTail
{
    private readonly object _gate = new();
    private readonly Queue<string> _lines = new();
    private readonly TaskOutputLines _reader;
    private readonly int _capacity;
    private int _total;

    public TaskOutputTail(int capacity = 500)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
        _reader = new(Add);
    }

    /// <summary>Every line written so far, of which only the newest are kept.</summary>
    public int Total { get { lock (_gate) return _total; } }

    /// <summary>Reads more of the pseudoconsole's output, colours and cursor moves dropped. From one thread at a time.</summary>
    public void Write(ReadOnlySpan<byte> bytes) => _reader.Write(bytes);

    public void Add(string line)
    {
        lock (_gate)
        {
            _lines.Enqueue(line);
            _total++;
            if (_lines.Count > _capacity) _lines.Dequeue();
        }
    }

    /// <summary>At most <paramref name="count"/> of the newest lines, oldest first.</summary>
    public IReadOnlyList<string> Last(int count)
    {
        lock (_gate) return [.. _lines.Skip(Math.Max(0, _lines.Count - Math.Max(count, 0)))];
    }
}
