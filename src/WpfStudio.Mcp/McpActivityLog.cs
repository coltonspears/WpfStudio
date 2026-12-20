namespace WpfStudio.Mcp;

/// <param name="Client">The name the client gave itself, when it gave one.</param>
/// <param name="Error">What the client was told, when the call failed.</param>
public sealed record McpActivity(DateTimeOffset Time, string Tool, string Client, double DurationMs, string? Error = null);

/// <summary>
/// The last calls agents made. A user who lets a program drive their IDE should be able to see what it did.
/// </summary>
public sealed class McpActivityLog
{
    private const int Capacity = 200;
    private readonly Queue<McpActivity> _entries = new();

    /// <summary>Raised on the thread that served the call.</summary>
    public event Action<McpActivity>? Added;

    public IReadOnlyList<McpActivity> Recent
    {
        get
        {
            lock (_entries) return [.. _entries];
        }
    }

    public void Add(McpActivity activity)
    {
        lock (_entries)
        {
            _entries.Enqueue(activity);
            while (_entries.Count > Capacity) _entries.Dequeue();
        }
        Added?.Invoke(activity);
    }
}
