using System.Collections.Concurrent;
using System.Diagnostics;

/// <summary>One request or moment, in milliseconds since the load was asked for.</summary>
internal sealed record Step(string Name, string? Detail, double StartMs, double EndMs);

/// <summary>What happened when, and whether anything still is.</summary>
internal sealed class Timeline
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ConcurrentQueue<Step> _steps = new();
    private readonly ConcurrentQueue<string> _notes = new();
    private readonly Lock _gate = new();
    private int _running;
    private double _lastEnded;

    public double Now => _clock.Elapsed.TotalMilliseconds;
    public IReadOnlyList<Step> Steps => _steps.ToArray();
    public IReadOnlyList<string> Notes => _notes.Distinct().ToArray();

    public void Note(string text) => _notes.Enqueue(text);

    public void Mark(string name, string? detail)
    {
        double now = Now;
        _steps.Enqueue(new(name, detail, now, now));
    }

    /// <summary>Times a request. One that was given up on is listed under a name of its own.</summary>
    public async Task<T> TimeAsync<T>(string name, string? detail, Func<Task<T>> request)
    {
        double start = Now;
        try
        {
            var answer = await request();
            _steps.Enqueue(new(name, detail, start, Now));
            return answer;
        }
        catch (OperationCanceledException)
        {
            _steps.Enqueue(new(name + " (superseded)", detail, start, Now));
            throw;
        }
    }

    /// <summary>Starts <paramref name="work"/> and counts it as going on until it ends. What it fails with becomes a note.</summary>
    public void Track(Func<Task> work) => _ = TrackAsync(work);

    private async Task TrackAsync(Func<Task> work)
    {
        lock (_gate) _running++;
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Note($"{exception.GetType().Name}: {exception.Message}");
        }
        finally
        {
            lock (_gate)
            {
                _running--;
                _lastEnded = Now;
            }
        }
    }

    /// <summary>When the last work ended, once none has been going on for <paramref name="pause"/>.</summary>
    public async Task<double> WhenQuietAsync(TimeSpan pause, CancellationToken token)
    {
        while (true)
        {
            lock (_gate)
                if (_running == 0 && Now - _lastEnded >= pause.TotalMilliseconds) return _lastEnded;
            await Task.Delay(50, token);
        }
    }
}
