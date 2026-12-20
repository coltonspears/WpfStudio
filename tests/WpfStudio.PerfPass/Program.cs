using System.Globalization;
using WpfStudio.PerfPass;

// Usage:
//   generate <empty folder>                       writes the synthetic solution and prints the .slnx path
//   core <folder> <out.json> [reps]               Core hot paths on that solution's large files
//   engine <solution> <out.json> [reps] [blocks]  the language engine on that solution (blocks: csharp,symbols,refs,find,xaml)
if (args.Length < 2)
{
    Console.Error.WriteLine("generate <folder> | core <folder> <out.json> [reps] | engine <solution> <out.json> [reps] [blocks]");
    return 2;
}
int reps = args.Length > 3 && int.TryParse(args[3], CultureInfo.InvariantCulture, out var parsed) ? parsed : 7;
var recorder = new PerfPassRecorder();
recorder.Notes.Add($"Processors {Environment.ProcessorCount}, {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, repetitions {reps}, started {DateTime.Now:HH:mm:ss}");
switch (args[0])
{
    case "generate":
        Console.WriteLine(PerfPassSolution.Write(Path.GetFullPath(args[1])));
        return 0;
    case "core":
        await new PerfPassCore(recorder, Path.GetFullPath(args[1]), reps).RunAsync();
        recorder.Write(args[2], "core");
        return 0;
    case "engine":
        var solution = Path.GetFullPath(args[1]);
        var blocks = args.Length > 4 ? args[4].Split(',', StringSplitOptions.TrimEntries) : null;
        // The engine keeps its saved models apart from the user's.
        var cache = Path.Combine(Path.GetTempPath(), "WpfStudio-perfpass-cache-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", cache);
        if (!OperatingSystem.IsWindows()) Environment.SetEnvironmentVariable("EnableWindowsTargeting", "true");
        await PerfPassEngine.RegisterAsync(solution);
        await new PerfPassEngine(recorder, solution, reps, block => blocks is null || blocks.Contains(block, StringComparer.OrdinalIgnoreCase)).RunAsync();
        recorder.Write(args[2], "engine");
        if (Directory.Exists(cache)) Directory.Delete(cache, recursive: true);
        return 0;
    default:
        Console.Error.WriteLine("Unknown command " + args[0]);
        return 2;
}
