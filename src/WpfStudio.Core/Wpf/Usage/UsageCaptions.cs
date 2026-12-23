using System.Globalization;
using System.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Core.Wpf.Usage;

/// <summary>The caption file of a usage video (WebVTT), for players and sites that show text over or beside it.</summary>
public static class UsageCaptions
{
    public static string Write(IReadOnlyList<PreviewDemoStep> steps, IReadOnlyList<PreviewDemoStepResult> results)
    {
        var text = new StringBuilder("WEBVTT\n");
        foreach (var (step, result) in steps.Zip(results))
            foreach (var (line, from, to) in PreviewDemoCaptions.Split(step.Narration))
            {
                double length = result.End - result.Start;
                text.Append('\n').Append(Time(result.Start + from * length)).Append(" --> ").Append(Time(result.Start + to * length)).Append('\n')
                    .Append(line.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)).Append('\n');
            }
        return text.ToString();
    }

    private static string Time(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
}
