using WpfStudio.App.Features.Testing;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Coverage;

/// <summary>
/// The coverage view as an agent reads and runs it: the result the user sees, and runs through the same merge, so that what an agent
/// measures shows up in the Tests pane and the editor's margin. Called on the UI thread.
/// </summary>
public sealed partial class CoverageViewModel
{
    /// <summary>The result shown, with each file's assembly, or null when there is none.</summary>
    public StudioCoverage? ForAgent()
    {
        if (Result is not { } result) return null;
        // A file built into two assemblies is named by the first; the tree shows it under each.
        var assemblies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in result.Assemblies)
            foreach (var part in assembly.Types.SelectMany(type => type.Parts))
                assemblies.TryAdd(part.Path, assembly.Name);
        var notes = Notes.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (EditedNote.Length > 0) notes.Add(EditedNote);
        return new(result.RanAt, result.Collector,
            [.. result.Files.Select(file => new StudioCoverageFile(file.Path, assemblies.GetValueOrDefault(file.Path), file.IsLocal,
                [.. file.Lines.Select(line => new StudioCoverageLine(line.Number, line.Hits, line.CoveredBranches, line.Branches))]))],
            notes);
    }

    /// <summary>Whether the file differs from the text the run measured: the editor's text when it is open, the file on disk otherwise.</summary>
    public async Task<bool> IsEditedForAgentAsync(string path, CancellationToken token)
    {
        if (Result?.For(path) is not { } file) return false;
        if (file.Stamp is not { } stamp) return true;
        var open = _host.OpenDocumentTexts();
        return await Task.Run(() => IsEdited(file.Path, stamp, open), token);
    }

    /// <summary>
    /// Runs the chosen tests with coverage as "Run all tests with coverage" does, merges what they wrote and shows it, and says how it went.
    /// </summary>
    public async Task<StudioCoverageRun> RunForAgentAsync(IReadOnlyList<StudioTestChoice> choices, CancellationToken token)
    {
        var before = Result;
        TestsViewModel.CoverageCollection? collection = null;
        // Refusals (a busy workspace) reach the agent; what goes wrong during the run is shown as the pane's own runs show it.
        await CollectAsync(async () => collection = await _tests.RunWithCoverageForAgentAsync(choices, token));
        token.ThrowIfCancellationRequested();
        bool collected = Result is not null && !ReferenceEquals(Result, before);
        var notes = Notes.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool cancelled = collection?.IsCancelled ?? false;
        string status = collection is null ? _tests.Status : collected ? Summary : cancelled ? "The run was cancelled." : "No coverage was collected.";
        return new(collection is not null, collected && !cancelled, cancelled, status, collected || collection is not null ? notes : []);
    }
}
