using System.Globalization;
using System.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Core.Wpf.Usage;

/// <summary>
/// The Markdown page about a view or control: what it is for, the video, each step with its picture, and its properties.
/// WpfStudio owns the part between its two marks and writes it again with every video; text around them stays.
/// </summary>
public static class UsagePage
{
    private const string Start = "<!-- usage: written by WpfStudio from usage.json -->";
    private const string End = "<!-- /usage -->";

    /// <param name="results">The steps as they are in the video, or null when none was made.</param>
    public static string Write(UsageFiles files, UsageScript script, PreviewDemoDescription? control, IReadOnlyList<PreviewDemoStepResult>? results, double seconds, string? existing)
    {
        var page = new StringBuilder();
        page.Append(Start).Append("\n# ").Append(script.Title.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(script.Summary)) page.Append('\n').Append(script.Summary.Trim().ReplaceLineEndings("\n")).Append('\n');
        // No Markdown viewer plays a video in place, so its picture is the way to it.
        if (File.Exists(files.Video) && results is not null)
        {
            string picture = File.Exists(files.Picture) ? Path.GetFileName(files.Picture) : Path.GetFileName(files.Still(1));
            page.Append("\n[![").Append(Text(script.Title)).Append("](").Append(Link(picture)).Append(")](").Append(Link(Path.GetFileName(files.Video))).Append(")\n\n")
                .Append("[Watch how it is used](").Append(Link(Path.GetFileName(files.Video))).Append(") (").Append(TimeSpan.FromSeconds(Math.Round(seconds)).ToString(@"m\:ss", CultureInfo.InvariantCulture)).Append(")\n");
        }
        else if (File.Exists(files.Picture)) page.Append("\n![").Append(Text(script.Title)).Append("](").Append(Link(Path.GetFileName(files.Picture))).Append(")\n");

        if (results is not null && script.Steps.Any(step => step.Narration.Length > 0))
        {
            page.Append("\n## Step by step\n");
            int number = 0;
            for (int index = 0; index < script.Steps.Count && index < results.Count; index++)
            {
                var step = script.Steps[index];
                if (step.Narration.Length == 0) continue;
                page.Append('\n').Append(++number).Append(". ").Append(Text(step.Narration)).Append('\n');
                if (File.Exists(files.Still(index + 1))) page.Append("\n   ![Step ").Append(number).Append("](").Append(Link(Path.GetFileName(files.Still(index + 1)))).Append(")\n");
            }
        }

        Properties(page, "Properties", control?.Properties, script.Properties);
        if (script.Sample is { Length: > 0 } sample) page.Append("\n## Markup\n\n```xml\n").Append(sample.Trim().ReplaceLineEndings("\n")).Append("\n```\n");
        page.Append(End).Append('\n');
        return Merge(existing, page.ToString());
    }

    private static void Properties(StringBuilder page, string heading, IReadOnlyList<PreviewDemoProperty>? properties, IReadOnlyList<UsagePropertyNote>? notes)
    {
        if (properties is not { Count: > 0 }) return;
        page.Append("\n## ").Append(heading).Append("\n\n| Name | Type | Shown here | |\n|---|---|---|---|\n");
        foreach (var property in properties)
        {
            string note = notes?.FirstOrDefault(candidate => candidate.Name.Equals(property.Name, StringComparison.OrdinalIgnoreCase))?.Description ?? "";
            if (note.Length == 0 && property.Options is { Count: > 0 } options) note = string.Join(", ", options);
            page.Append("| `").Append(property.Name).Append("` | ").Append(Cell(property.Type)).Append(" | ").Append(Cell(property.Value)).Append(" | ").Append(Cell(note)).Append(" |\n");
        }
    }

    /// <summary>The page with the part WpfStudio owns replaced; a page without the marks keeps its text below the new part.</summary>
    private static string Merge(string? existing, string written)
    {
        if (string.IsNullOrWhiteSpace(existing)) return written;
        string page = existing.ReplaceLineEndings("\n");
        int start = page.IndexOf(Start, StringComparison.Ordinal), end = start < 0 ? -1 : page.IndexOf(End, start, StringComparison.Ordinal);
        if (end < 0) return written + "\n" + page.TrimStart();
        string below = page[(end + End.Length)..].TrimStart('\n');
        return page[..start] + written + (below.Trim().Length > 0 ? "\n" + below : "");
    }

    private static string Cell(string text) => Text(text).Replace("|", "\\|", StringComparison.Ordinal);
    private static string Text(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace("<", "&lt;", StringComparison.Ordinal);
    private static string Link(string file) => Uri.EscapeDataString(file);
}
