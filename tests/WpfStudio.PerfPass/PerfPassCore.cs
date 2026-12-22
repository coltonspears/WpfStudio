using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Core.History;
using WpfStudio.Core.Search;
using WpfStudio.Core.Text;

namespace WpfStudio.PerfPass;

/// <summary>The Core code the editor runs per keystroke, per scroll or per save, on the synthetic solution's large files.</summary>
internal sealed class PerfPassCore(PerfPassRecorder recorder, string root, int reps)
{
    public async Task RunAsync()
    {
        var large = await File.ReadAllTextAsync(Path.Combine(root, "Shared.Core", "Large", "GeneratedCatalog.cs")).ConfigureAwait(false);
        // A second version with an edit every 50 lines, as after a reformat or a merge.
        var lines = TextDiff.SplitLines(large);
        var edited = string.Join("\n", lines.Select((line, i) => i % 50 == 25 ? line.Replace("count", "amount", StringComparison.Ordinal) : line));
        var oneLine = large.Insert(large.Length / 2, "        // a comment typed in the middle\n");
        var name = new Regex("Name", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var word = new Regex(@"\bDescribe\d+\b", RegexOptions.CultureInvariant);

        for (int rep = 0; rep <= reps; rep++)
        {
            recorder.Time("Core: text search in a 8,000-line file (\"Name\", ignore case)", () => TextSearch.FindIn("x", large, name), r => $"{r.Count} lines");
            recorder.Time("Core: text search in a 8,000-line file (\\bDescribe\\d+\\b)", () => TextSearch.FindIn("x", large, word), r => $"{r.Count} lines");
            recorder.Time("Core: diff of a 8,000-line file, one line added", () => TextDiff.Compute(large, oneLine), r => $"{r.Rows.Count} rows, +{r.AddedLines} -{r.RemovedLines}");
            recorder.Time("Core: diff of a 8,000-line file, 200 lines changed", () => TextDiff.Compute(large, edited), r => $"{r.Rows.Count} rows, +{r.AddedLines} -{r.RemovedLines}, exact {r.IsExact}");
            recorder.Time("Core: diff of a 8,000-line file, lines only (change margin)", () => TextDiff.Compute(large, edited, wordSpans: false), r => $"{r.Rows.Count} rows");
            recorder.Time("Core: folding regions of a 8,000-line file", () => CSharpFolding.Find(large), r => $"{r.Count} regions");
            recorder.Time("Core: line anchors followed across an edit (200 bookmarks)", () => LineAnchors.Follow(large, oneLine, [.. Enumerable.Range(0, 200).Select(i => i * 50)]),
                r => string.Join(",", r.Take(5)));
            recorder.Time("Core: completion match ranges (1,000 names)", () =>
            {
                int count = 0;
                for (int i = 0; i < 1000; i++) count += CompletionMatch.Ranges("Describe" + i, "dsc").Count;
                return count;
            }, r => r.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // Local history: what saving a large file costs.
        var history = Path.Combine(root, "..", Path.GetFileName(root) + "-history-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LocalHistoryStore(history, Path.Combine(root, "PerfPass.slnx"));
            var path = Path.Combine(root, "Shared.Core", "Large", "GeneratedCatalog.cs");
            var builder = new StringBuilder(large);
            for (int rep = 0; rep <= reps; rep++)
            {
                builder.Append("// save ").Append(rep).Append('\n');
                var text = builder.ToString();
                await recorder.TimeAsync("Core: local history capture of a 8,000-line file", () => store.AddAsync(path, text, LocalHistoryReason.Saved), r => r is null ? "skipped" : $"{r.Size} bytes");
            }
            await recorder.TimeAsync("Core: local history entries of that file", () => store.EntriesForAsync(path), r => $"{r.Count} entries");
        }
        finally
        {
            if (Directory.Exists(history)) Directory.Delete(history, recursive: true);
        }
    }
}
