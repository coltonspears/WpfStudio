using System.Globalization;
using System.Text.Json;

namespace WpfStudio.Core.Benchmarks;

/// <summary>What one or more BenchmarkDotNet JSON reports held, and what could not be read from them.</summary>
/// <param name="DebuggerAttached">The report says a debugger was attached to the benchmark process, which makes its numbers unreliable.</param>
/// <param name="Configuration">The build configuration the report names (RELEASE, DEBUG); null when it does not say.</param>
public sealed record BenchmarkReport(IReadOnlyList<BenchmarkResult> Results, string? BenchmarkDotNetVersion, string? Runtime, bool DebuggerAttached, string? Configuration,
    IReadOnlyList<string> Problems);

/// <summary>
/// Reads the JSON reports BenchmarkDotNet's json and fulljson exporters write (<c>*-report-full-compressed.json</c> and
/// <c>*-report-full.json</c>). The format changed across versions, so every field is optional and several names are tried: a value
/// that is missing, not a number or not finite is read as unknown rather than failing the report. Garbage collections are read as
/// counts per 1,000 operations, from the memory section's totals or, in reports without it, from the metrics.
/// </summary>
public static class BenchmarkReportReader
{
    public const string FullSuffix = "-report-full.json", CompressedSuffix = "-report-full-compressed.json";

    /// <summary>
    /// The reports under an artifacts folder, one per report title: the indented one when both kinds were written, since they hold
    /// the same results. Empty when the folder does not exist.
    /// </summary>
    public static IReadOnlyList<string> Find(string artifactsDirectory)
    {
        if (!Directory.Exists(artifactsDirectory)) return [];
        var reports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(artifactsDirectory, "*-report-full*.json", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(path);
            if (name.EndsWith(FullSuffix, StringComparison.OrdinalIgnoreCase)) reports[Path.Combine(Path.GetDirectoryName(path)!, name[..^FullSuffix.Length])] = path;
            else if (name.EndsWith(CompressedSuffix, StringComparison.OrdinalIgnoreCase)) reports.TryAdd(Path.Combine(Path.GetDirectoryName(path)!, name[..^CompressedSuffix.Length]), path);
        }
        return [.. reports.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Select(pair => pair.Value)];
    }

    /// <summary>Reads every report and puts their results together; a report that cannot be read is named in the problems.</summary>
    public static BenchmarkReport ReadFiles(IReadOnlyList<string> paths)
    {
        var reports = new List<BenchmarkReport>();
        var problems = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                reports.Add(Read(File.ReadAllText(path)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                problems.Add($"{Path.GetFileName(path)} could not be read: {exception.Message}");
            }
        }
        var results = reports.SelectMany(report => report.Results).DistinctBy(result => (result.Key, result.Job)).ToArray();
        return new(results, reports.Select(r => r.BenchmarkDotNetVersion).FirstOrDefault(v => v is not null), reports.Select(r => r.Runtime).FirstOrDefault(r => r is not null),
            reports.Any(r => r.DebuggerAttached), reports.Select(r => r.Configuration).FirstOrDefault(c => c is not null), [.. problems, .. reports.SelectMany(r => r.Problems)]);
    }

    /// <summary>Reads one report.</summary>
    /// <exception cref="JsonException">The text is not JSON, or not a JSON object.</exception>
    public static BenchmarkReport Read(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("A BenchmarkDotNet report is a JSON object.");
        var host = Get(root, "HostEnvironmentInfo");
        string? version = Text(host, "BenchmarkDotNetVersion"), hostRuntime = Text(host, "RuntimeVersion"), configuration = Text(host, "Configuration");
        bool debugger = Get(host, "HasAttachedDebugger") is { ValueKind: JsonValueKind.True };
        var results = new List<BenchmarkResult>();
        int unnamed = 0;
        if (Get(root, "Benchmarks") is { ValueKind: JsonValueKind.Array } benchmarks)
            foreach (var benchmark in benchmarks.EnumerateArray())
            {
                if (benchmark.ValueKind == JsonValueKind.Object && ReadBenchmark(benchmark, hostRuntime) is { } result) results.Add(result);
                else unnamed++;
            }
        var problems = new List<string>();
        if (unnamed > 0) problems.Add($"{unnamed} {(unnamed == 1 ? "entry" : "entries")} of the report named no benchmark and {(unnamed == 1 ? "was" : "were")} left out.");
        return new(results, version, hostRuntime, debugger, configuration, problems);
    }

    /// <summary>
    /// Fills in each result's ratio to its class's baseline: the result of the baseline method with the same parameters in the same job,
    /// as BenchmarkDotNet's Ratio column. Results without a baseline, or with a baseline that measured nothing, keep no ratio.
    /// </summary>
    public static IReadOnlyList<BenchmarkResult> WithRatios(IReadOnlyList<BenchmarkResult> results, Func<BenchmarkResult, bool> isBaseline)
    {
        // Two baselines in one group leave it without one, as they leave BenchmarkDotNet's column empty.
        var baselines = new Dictionary<(string, string, string, string), BenchmarkResult?>();
        foreach (var result in results.Where(isBaseline))
        {
            var group = GroupOf(result);
            baselines[group] = baselines.ContainsKey(group) ? null : result;
        }
        return [.. results.Select(result => baselines.TryGetValue(GroupOf(result), out var baseline) && baseline?.MeanNs is { } baseMean && baseMean > 0 && result.MeanNs is { } mean
            ? result with { Ratio = mean / baseMean }
            : result with { Ratio = null })];

        static (string, string, string, string) GroupOf(BenchmarkResult result) => (result.Namespace, result.Type, result.Job, result.Parameters);
    }

    private static BenchmarkResult? ReadBenchmark(JsonElement benchmark, string? hostRuntime)
    {
        string? space = Text(benchmark, "Namespace"), type = Text(benchmark, "Type"), method = Text(benchmark, "Method") ?? Text(benchmark, "MethodTitle");
        if ((type is null || method is null) && Text(benchmark, "FullName") is { } fullName) (space, type, method) = SplitFullName(fullName, space, type, method);
        if (string.IsNullOrEmpty(type) || string.IsNullOrEmpty(method)) return null;
        var display = Text(benchmark, "DisplayInfo");
        var jobDisplay = JobText(benchmark) ?? JobOfDisplay(display);
        var job = jobDisplay is null ? "" : jobDisplay.Split('(', 2)[0].Trim();
        var runtime = Text(benchmark, "Runtime") ?? RuntimeOf(jobDisplay) ?? hostRuntime;

        var statistics = Get(benchmark, "Statistics");
        double? mean = Number(statistics, "Mean"), median = Number(statistics, "Median") ?? Number(Get(statistics, "Percentiles"), "P50"),
            deviation = Number(statistics, "StandardDeviation", "StdDev"),
            error = Number(Get(statistics, "ConfidenceInterval"), "Margin") ?? Number(statistics, "Error", "Margin");

        double? allocated = null, gen0 = null, gen1 = null, gen2 = null;
        if (Get(benchmark, "Memory", "GcStats") is { ValueKind: JsonValueKind.Object } memory)
        {
            allocated = Number(memory, "BytesAllocatedPerOperation", "AllocatedBytesPerOperation", "AllocatedBytes", "Allocated");
            if (Number(memory, "TotalOperations") is { } operations && operations > 0)
            {
                gen0 = PerThousand(Number(memory, "Gen0Collections", "Gen0"), operations);
                gen1 = PerThousand(Number(memory, "Gen1Collections", "Gen1"), operations);
                gen2 = PerThousand(Number(memory, "Gen2Collections", "Gen2"), operations);
            }
        }
        if (Get(benchmark, "Metrics") is { ValueKind: JsonValueKind.Array } metrics)
            foreach (var metric in metrics.EnumerateArray())
            {
                if (metric.ValueKind != JsonValueKind.Object || Number(metric, "Value") is not { } value) continue;
                var descriptor = Get(metric, "Descriptor");
                var id = Text(descriptor, "Id") ?? Text(metric, "Id") ?? "";
                var shown = Text(descriptor, "DisplayName") ?? Text(metric, "DisplayName") ?? "";
                if (Is(id, shown, "Allocated Memory", "Allocated")) allocated ??= value;
                else if (Is(id, shown, "Gen0Collects", "Gen0")) gen0 ??= value;
                else if (Is(id, shown, "Gen1Collects", "Gen1")) gen1 ??= value;
                else if (Is(id, shown, "Gen2Collects", "Gen2")) gen2 ??= value;
            }
        return new(space ?? "", type, method, Text(benchmark, "Parameters") ?? "", job, runtime, mean, error, deviation, median, allocated, gen0, gen1, gen2);

        static bool Is(string id, string shown, string idName, string shownName) =>
            id.Equals(idName, StringComparison.OrdinalIgnoreCase) || shown.Equals(shownName, StringComparison.OrdinalIgnoreCase);
        static double? PerThousand(double? count, double operations) => count is { } value ? value / operations * 1000 : null;
    }

    /// <summary>"Shop.Benchmarks.Sorting.Quick(N: 10)" as namespace, type and method, keeping whatever the report gave of them.</summary>
    private static (string?, string?, string?) SplitFullName(string fullName, string? space, string? type, string? method)
    {
        var name = fullName.Split('(', 2)[0].Trim();
        var dot = name.LastIndexOf('.');
        if (dot <= 0) return (space, type, method ?? (name.Length > 0 ? name : null));
        method ??= name[(dot + 1)..];
        var owner = name[..dot];
        if (type is null)
        {
            if (space is { Length: > 0 } && owner.StartsWith(space + ".", StringComparison.Ordinal)) type = owner[(space.Length + 1)..];
            else
            {
                var last = owner.LastIndexOf('.');
                type = last < 0 ? owner : owner[(last + 1)..];
                space ??= last < 0 ? "" : owner[..last];
            }
        }
        return (space, type, method);
    }

    /// <summary>The job of a report entry that names it: a text, or an object with an id or a display text.</summary>
    private static string? JobText(JsonElement benchmark) => Get(benchmark, "Job") is { } job
        ? job.ValueKind == JsonValueKind.String ? Clean(job.GetString()) : Text(job, "DisplayInfo") ?? Text(job, "Id")
        : null;

    /// <summary>"Sorting.Quick: ShortRun(IterationCount=3) [N=10]" says the job after the colon, before the parameters.</summary>
    private static string? JobOfDisplay(string? display)
    {
        if (display is null) return null;
        var colon = display.IndexOf(": ", StringComparison.Ordinal);
        if (colon < 0) return null;
        var job = display[(colon + 2)..];
        var parameters = job.IndexOf(" [", StringComparison.Ordinal);
        return Clean(parameters >= 0 ? job[..parameters] : job);
    }

    /// <summary>"ShortRun(Runtime=.NET 8.0, IterationCount=3)" names its runtime; most jobs do not.</summary>
    private static string? RuntimeOf(string? job)
    {
        if (job is null) return null;
        var at = job.IndexOf("Runtime=", StringComparison.Ordinal);
        if (at < 0) return null;
        var value = job[(at + "Runtime=".Length)..];
        var end = value.IndexOfAny([',', ')']);
        return Clean(end >= 0 ? value[..end] : value);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The first of the named properties that the object has, compared without case; null for a missing one, or when the element is not an object.</summary>
    private static JsonElement? Get(JsonElement? element, params string[] names)
    {
        if (element is not { ValueKind: JsonValueKind.Object } value) return null;
        foreach (var name in names)
            foreach (var property in value.EnumerateObject())
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return property.Value.ValueKind == JsonValueKind.Null ? null : property.Value;
        return null;
    }

    private static string? Text(JsonElement? element, params string[] names) => Get(element, names) is { ValueKind: JsonValueKind.String } text ? Clean(text.GetString()) : null;

    /// <summary>A finite number, written as a number or as a text; anything else is unknown.</summary>
    private static double? Number(JsonElement? element, params string[] names)
    {
        if (Get(element, names) is not { } value) return null;
        double number;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (!value.TryGetDouble(out number)) return null;
        }
        else if (value.ValueKind != JsonValueKind.String || !double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return null;
        return double.IsFinite(number) ? number : null;
    }
}
