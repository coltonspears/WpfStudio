using System.Text.Json;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

/// <summary>Writes the sampled stacks in the speedscope file format, one profile per thread, so a trace can be read outside WpfStudio.</summary>
internal static class SpeedscopeExport
{
    public static void Write(TraceModel model, string path, CancellationToken token)
    {
        using var file = File.Create(path);
        using var json = new Utf8JsonWriter(file);
        json.WriteStartObject();
        json.WriteString("$schema", "https://www.speedscope.app/file-format-schema.json");
        json.WriteString("name", model.ProcessName);
        json.WriteString("exporter", "WpfStudio");
        json.WriteStartObject("shared");
        json.WriteStartArray("frames");
        foreach (var frame in model.Frames)
        {
            json.WriteStartObject();
            json.WriteString("name", frame.Method);
            if (frame.Module.Length > 0) json.WriteString("file", frame.Module);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
        json.WriteStartArray("profiles");
        var path2 = new List<int>();
        for (int thread = 0; thread < model.Threads.Length; thread++)
        {
            token.ThrowIfCancellationRequested();
            var info = model.Threads[thread];
            if (info.ActiveMs + info.BlockedMs <= 0) continue;
            json.WriteStartObject();
            json.WriteString("type", "sampled");
            json.WriteString("name", $"{info.Name} ({info.Id})");
            json.WriteString("unit", "milliseconds");
            json.WriteNumber("startValue", 0);
            var weights = new List<float>();
            json.WriteStartArray("samples");
            double total = 0;
            for (int i = 0; i < model.SampleTime.Length; i++)
            {
                // Idle time is most of a trace and says nothing: leaving it out keeps the file readable.
                if (model.SampleThread[i] != thread || model.SampleState[i] == (byte)TraceThreadState.Idle) continue;
                path2.Clear();
                for (int node = model.SampleStack[i]; node > 0; node = model.Stacks.Parent(node)) path2.Add(model.Stacks.Frame(node));
                json.WriteStartArray();
                for (int frame = path2.Count - 1; frame >= 0; frame--) json.WriteNumberValue(path2[frame]);
                json.WriteEndArray();
                weights.Add(model.SampleWeight[i]);
                total += model.SampleWeight[i];
            }
            json.WriteEndArray();
            json.WriteStartArray("weights");
            foreach (float weight in weights) json.WriteNumberValue(Math.Round(weight, 3));
            json.WriteEndArray();
            json.WriteNumber("endValue", Math.Round(total, 3));
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }
}
