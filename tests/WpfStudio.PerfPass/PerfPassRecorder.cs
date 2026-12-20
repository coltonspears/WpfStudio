using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace WpfStudio.PerfPass;

/// <summary>
/// Times operations and counts what they allocate. Time depends on what else the machine runs; allocated bytes do not, so both
/// are kept. Each operation's samples are written as JSON, and a summary of median and worst goes to the console.
/// </summary>
internal sealed class PerfPassRecorder
{
    private readonly Dictionary<string, List<Sample>> _samples = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private readonly Dictionary<string, string> _results = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    public List<string> Notes { get; } = [];

    public sealed record Sample(double Milliseconds, long AllocatedBytes);

    public async Task<T> TimeAsync<T>(string name, Func<Task<T>> operation, Func<T, string>? describe = null)
    {
        long allocated = GC.GetTotalAllocatedBytes(precise: false);
        var clock = Stopwatch.StartNew();
        var result = await operation().ConfigureAwait(false);
        clock.Stop();
        Add(name, clock.Elapsed.TotalMilliseconds, GC.GetTotalAllocatedBytes(precise: false) - allocated);
        if (describe is not null) _results[name] = describe(result);
        return result;
    }

    public T Time<T>(string name, Func<T> operation, Func<T, string>? describe = null)
    {
        long allocated = GC.GetTotalAllocatedBytes(precise: false);
        var clock = Stopwatch.StartNew();
        var result = operation();
        clock.Stop();
        Add(name, clock.Elapsed.TotalMilliseconds, GC.GetTotalAllocatedBytes(precise: false) - allocated);
        if (describe is not null) _results[name] = describe(result);
        return result;
    }

    public void Add(string name, double milliseconds, long allocated)
    {
        if (!_samples.TryGetValue(name, out var list))
        {
            _samples[name] = list = [];
            _order.Add(name);
        }
        list.Add(new(milliseconds, allocated));
    }

    public void Result(string name, string value) => _results[name] = value;

    public static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return double.NaN;
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
    }

    /// <summary>The first sample of each operation is the warm-up; the median and worst are of the others when there are any.</summary>
    public void Write(string output, string label)
    {
        var rows = _order.Select(name =>
        {
            var all = _samples[name];
            var warm = all.Count > 1 ? all.Skip(1).ToList() : all;
            return new
            {
                Name = name, Count = all.Count, FirstMs = all[0].Milliseconds,
                MedianMs = Median(warm.Select(s => s.Milliseconds)), WorstMs = warm.Max(s => s.Milliseconds),
                MedianAllocatedBytes = (long)Median(warm.Select(s => (double)s.AllocatedBytes)),
                Samples = all, Result = _results.GetValueOrDefault(name),
            };
        }).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, JsonSerializer.Serialize(new { Label = label, Notes, Rows = rows }, Indented));
        foreach (var row in rows)
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-70} n={1,3} first={2,9:0.0} p50={3,9:0.0} max={4,9:0.0} ms  alloc p50={5,12:N0} B",
                row.Name, row.Count, row.FirstMs, row.MedianMs, row.WorstMs, row.MedianAllocatedBytes));
        foreach (var note in Notes) Console.WriteLine(note);
    }
}
