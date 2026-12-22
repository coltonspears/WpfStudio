using System.Text.Json;
using WpfStudio.Core.Benchmarks;

namespace WpfStudio.Core.Tests.Benchmarks;

/// <summary>
/// BenchmarkDotNet's JSON reports, written here by hand in the shape the 0.13 and 0.14 exporters give them: the indented full report
/// with a memory section (BytesAllocatedPerOperation and raw collection counts), the compressed one whose allocations and collections
/// are only in its metrics, and one with most fields missing or unreadable.
/// </summary>
public sealed class BenchmarkReportReaderTests
{
    internal const string Version013 = """
        {
          "Title": "Shop.Benchmarks.SortingBenchmarks-20241201-101500",
          "HostEnvironmentInfo": {
            "BenchmarkDotNetCaption": "BenchmarkDotNet",
            "BenchmarkDotNetVersion": "0.13.12",
            "OsVersion": "Windows 11 (10.0.22631)",
            "ProcessorName": "Example CPU",
            "PhysicalProcessorCount": 1,
            "PhysicalCoreCount": 8,
            "LogicalCoreCount": 16,
            "RuntimeVersion": ".NET 8.0.2 (8.0.224.6711)",
            "Architecture": "X64",
            "HasAttachedDebugger": false,
            "HasRyuJit": true,
            "Configuration": "RELEASE",
            "DotNetCliVersion": "8.0.200",
            "ChronometerFrequency": { "Hertz": 10000000 },
            "HardwareTimerKind": "Unknown"
          },
          "Benchmarks": [
            {
              "DisplayInfo": "SortingBenchmarks.ArraySort: ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3) [N=1000]",
              "Namespace": "Shop.Benchmarks",
              "Type": "SortingBenchmarks",
              "Method": "ArraySort",
              "MethodTitle": "ArraySort",
              "Parameters": "N=1000",
              "FullName": "Shop.Benchmarks.SortingBenchmarks.ArraySort(N: 1000)",
              "HardwareIntrinsics": "AVX2,AES,BMI1,BMI2,FMA,LZCNT,PCLMUL,POPCNT VectorSize=256",
              "Statistics": {
                "OriginalValues": [ 12100.5, 12345.6, 12590.7 ],
                "N": 3,
                "Min": 12100.5,
                "Mean": 12345.6,
                "Median": 12300.1,
                "Max": 12590.7,
                "StandardError": 121.5,
                "Variance": 44268.16,
                "StandardDeviation": 210.4,
                "ConfidenceInterval": { "N": 3, "Mean": 12345.6, "StandardError": 121.5, "Level": 12, "Margin": 3838.2, "Lower": 8507.4, "Upper": 16183.8 },
                "Percentiles": { "P0": 12100.5, "P25": 12200.0, "P50": 12300.1, "P67": 12400.0, "P80": 12500.0, "P85": 12520.0, "P90": 12550.0, "P95": 12570.0, "P100": 12590.7 }
              },
              "Memory": { "Gen0Collections": 5, "Gen1Collections": 0, "Gen2Collections": 0, "TotalOperations": 65536, "BytesAllocatedPerOperation": 4024 },
              "Measurements": [ { "IterationMode": "Workload", "IterationStage": "Result", "LaunchIndex": 1, "IterationIndex": 1, "Operations": 16384, "Nanoseconds": 202270720 } ]
            },
            {
              "DisplayInfo": "SortingBenchmarks.LinqOrder: ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3) [N=1000]",
              "Namespace": "Shop.Benchmarks",
              "Type": "SortingBenchmarks",
              "Method": "LinqOrder",
              "MethodTitle": "LinqOrder",
              "Parameters": "N=1000",
              "FullName": "Shop.Benchmarks.SortingBenchmarks.LinqOrder(N: 1000)",
              "Statistics": { "N": 3, "Mean": 24691.2, "Median": 24600.0, "StandardDeviation": 300.0, "ConfidenceInterval": { "Margin": 5000.0 } },
              "Memory": { "Gen0Collections": 10, "Gen1Collections": 1, "Gen2Collections": 0, "TotalOperations": 32768, "BytesAllocatedPerOperation": 8112 }
            }
          ]
        }
        """;

    // Compressed, as --exporters json writes it; allocations and collections come only from the metrics, and the median from the percentiles.
    internal const string Version014 = """{"Title":"Shop.Benchmarks.Parsing-20241215-090000","HostEnvironmentInfo":{"BenchmarkDotNetCaption":"BenchmarkDotNet","BenchmarkDotNetVersion":"0.14.0","OsVersion":"Ubuntu 24.04","RuntimeVersion":".NET 9.0.0 (9.0.24.52809)","Architecture":"X64","HasAttachedDebugger":true,"Configuration":"RELEASE"},"Benchmarks":[{"DisplayInfo":"Outer.Inner.Parse: DefaultJob(Runtime=.NET 9.0)","Namespace":"Shop.Benchmarks","Type":"Outer.Inner","Method":"Parse","MethodTitle":"Parse","Parameters":"","FullName":"Shop.Benchmarks.Outer.Inner.Parse","Statistics":{"N":15,"Mean":1534000.5,"StandardDeviation":"12000.25","ConfidenceInterval":{"Margin":25000.75},"Percentiles":{"P50":1530000.0}},"Metrics":[{"Value":7.8125,"Descriptor":{"Id":"Gen0Collects","DisplayName":"Gen0","Legend":"GC Generation 0 collects per 1000 operations","NumberFormat":"#0.0000","UnitType":0,"Unit":"Count","TheGreaterTheBetter":false,"PriorityInCategory":0}},{"Value":1.25,"Descriptor":{"Id":"Gen1Collects","DisplayName":"Gen1","UnitType":0}},{"Value":1048576,"Descriptor":{"Id":"Allocated Memory","DisplayName":"Allocated","Legend":"Allocated memory per single operation (managed only, inclusive, 1KB = 1024B)","NumberFormat":"0.##","UnitType":2,"Unit":"B","TheGreaterTheBetter":false,"PriorityInCategory":0}}]},{"DisplayInfo":"Cache<Int32>.Get: DefaultJob(Runtime=.NET 9.0)","Namespace":"Shop.Benchmarks","Type":"Cache<Int32>","Method":"Get","Parameters":"Size=16&Mode=Fast","Statistics":{"Mean":0.25,"StandardDeviation":0.01,"Median":0.24,"ConfidenceInterval":{"Margin":0.02}}}]}""";

    internal const string MissingFields = """
        {
          "Benchmarks": [
            { "DisplayInfo": "Broken.Throws: Dry", "Namespace": "Shop", "Type": "Broken", "Method": "Throws", "Statistics": null },
            { "Namespace": "Shop", "Type": "Odd", "Method": "NotANumber", "Statistics": { "Mean": "NaN", "StandardDeviation": "Infinity", "Median": 5 } },
            { "FullName": "Shop.Deep.Named.Only(N: 3)", "Statistics": { "Mean": 42 } },
            { "Statistics": { "Mean": 1 } },
            "not an object"
          ]
        }
        """;

    [Fact]
    public void AnIndentedReportWithAMemorySectionGivesTimesAllocationsAndCollectionsPerThousandOperations()
    {
        var report = BenchmarkReportReader.Read(Version013);
        Assert.Equal("0.13.12", report.BenchmarkDotNetVersion);
        Assert.Equal(".NET 8.0.2 (8.0.224.6711)", report.Runtime);
        Assert.Equal("RELEASE", report.Configuration);
        Assert.False(report.DebuggerAttached);
        Assert.Empty(report.Problems);
        var sort = report.Results[0];
        Assert.Equal(("Shop.Benchmarks", "SortingBenchmarks", "ArraySort", "N=1000", "ShortRun"), (sort.Namespace, sort.Type, sort.Method, sort.Parameters, sort.Job));
        Assert.Equal((12345.6, 3838.2, 210.4, 12300.1), (sort.MeanNs, sort.ErrorNs, sort.StdDevNs, sort.MedianNs));
        Assert.Equal(4024, sort.AllocatedBytes);
        Assert.Equal(5d / 65536 * 1000, sort.Gen0!.Value, 9);
        Assert.Equal((0d, 0d), (sort.Gen1, sort.Gen2));
        Assert.Equal(".NET 8.0.2 (8.0.224.6711)", sort.Runtime);
        Assert.Equal("Shop.Benchmarks.SortingBenchmarks.ArraySort", sort.FilterName);
        Assert.Equal("Shop.Benchmarks.SortingBenchmarks.ArraySort(N=1000)", sort.Key);
        Assert.Equal(8112, report.Results[1].AllocatedBytes);
    }

    [Fact]
    public void ACompressedReportWithMetricsOnlyGivesTheSameKindsOfValues()
    {
        var report = BenchmarkReportReader.Read(Version014);
        Assert.Equal("0.14.0", report.BenchmarkDotNetVersion);
        Assert.True(report.DebuggerAttached);
        var parse = report.Results[0];
        Assert.Equal(("Outer.Inner", "Parse", "", "DefaultJob", ".NET 9.0"), (parse.Type, parse.Method, parse.Parameters, parse.Job, parse.Runtime));
        // A number written as text still counts; the median comes from the 50th percentile when the report has no median.
        Assert.Equal((1534000.5, 25000.75, 12000.25, 1530000.0), (parse.MeanNs, parse.ErrorNs, parse.StdDevNs, parse.MedianNs));
        Assert.Equal((1048576d, 7.8125, 1.25), (parse.AllocatedBytes, parse.Gen0, parse.Gen1));
        Assert.Null(parse.Gen2);
        var cache = report.Results[1];
        Assert.Equal(("Cache<Int32>", "Size=16&Mode=Fast"), (cache.Type, cache.Parameters));
        Assert.Null(cache.AllocatedBytes);
        Assert.Equal("Shop.Benchmarks.Cache<Int32>.Get", cache.FilterName);
    }

    [Fact]
    public void MissingAndUnreadableFieldsAreUnknownAndAnEntryWithoutANameIsLeftOutAndSaidSo()
    {
        var report = BenchmarkReportReader.Read(MissingFields);
        Assert.Null(report.BenchmarkDotNetVersion);
        Assert.Null(report.Runtime);
        Assert.Equal(3, report.Results.Count);
        var broken = report.Results[0];
        Assert.Equal(("Broken", "Throws", "Dry"), (broken.Type, broken.Method, broken.Job));
        Assert.False(broken.HasTime);
        Assert.Null(broken.AllocatedBytes);
        var odd = report.Results[1];
        Assert.Equal((null, null, 5d), (odd.MeanNs, odd.StdDevNs, odd.MedianNs));
        Assert.Equal("", odd.Job);
        var named = report.Results[2];
        Assert.Equal(("Shop.Deep", "Named", "Only", 42d), (named.Namespace, named.Type, named.Method, named.MeanNs));
        Assert.Equal("2 entries of the report named no benchmark and were left out.", Assert.Single(report.Problems));
    }

    [Fact]
    public void TextThatIsNotAReportIsRefused()
    {
        Assert.ThrowsAny<JsonException>(() => BenchmarkReportReader.Read("[1, 2]"));
        Assert.ThrowsAny<JsonException>(() => BenchmarkReportReader.Read("no json"));
        Assert.Empty(BenchmarkReportReader.Read("{}").Results);
    }

    [Fact]
    public void TheIndentedReportIsPreferredAndEachTitleIsReadOnceWhileABrokenFileIsNamed()
    {
        var folder = Directory.CreateTempSubdirectory("wpfstudio-benchmark-reports-").FullName;
        try
        {
            var results = Directory.CreateDirectory(Path.Combine(folder, "results")).FullName;
            File.WriteAllText(Path.Combine(results, "Shop.Benchmarks.SortingBenchmarks-report-full.json"), Version013);
            File.WriteAllText(Path.Combine(results, "Shop.Benchmarks.SortingBenchmarks-report-full-compressed.json"), "{ broken");
            File.WriteAllText(Path.Combine(results, "Shop.Benchmarks.Parsing-report-full-compressed.json"), Version014);
            File.WriteAllText(Path.Combine(results, "Shop.Benchmarks.Parsing-report.csv"), "Method,Mean");
            var files = BenchmarkReportReader.Find(folder);
            Assert.Equal(["Shop.Benchmarks.Parsing-report-full-compressed.json", "Shop.Benchmarks.SortingBenchmarks-report-full.json"], files.Select(Path.GetFileName));
            var report = BenchmarkReportReader.ReadFiles(files);
            Assert.Equal(4, report.Results.Count);
            Assert.Empty(report.Problems);

            var broken = Path.Combine(results, "Other-report-full.json");
            File.WriteAllText(broken, "{ broken");
            Assert.Contains(BenchmarkReportReader.ReadFiles([.. files, broken]).Problems, problem => problem.StartsWith("Other-report-full.json could not be read", StringComparison.Ordinal));
            Assert.Empty(BenchmarkReportReader.Find(Path.Combine(folder, "missing")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheRatioIsToTheBaselineWithTheSameParametersAndJob()
    {
        var results = BenchmarkReportReader.Read(Version013).Results;
        var other = results[0] with { Parameters = "N=10", MeanNs = 100 };
        var withRatios = BenchmarkReportReader.WithRatios([.. results, other], result => result.Method == "ArraySort");
        Assert.Equal(1, withRatios[0].Ratio);
        Assert.Equal(24691.2 / 12345.6, withRatios[1].Ratio!.Value, 9);
        Assert.Equal(1, withRatios[2].Ratio);
        // No baseline, or two in one group: no ratio.
        Assert.All(BenchmarkReportReader.WithRatios(results, _ => false), result => Assert.Null(result.Ratio));
        Assert.All(BenchmarkReportReader.WithRatios(results, _ => true), result => Assert.Null(result.Ratio));
    }
}
