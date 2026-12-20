using System.Diagnostics;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace;

/// <summary>Repeated XAML values: the search across the solution, its edit, and "Use resource" at the caret.</summary>
public sealed partial class WorkspaceEngine
{
    /// <summary>The last search's groups that match an existing resource, so that the caret can offer "everywhere" with a count.</summary>
    private volatile IReadOnlyList<XamlRepeatedValueGroup> _repeatedWithResources = [];

    /// <summary>
    /// Reads every XAML file of the solution once and groups the literal values it repeats. Open buffers stand in for their files.
    /// Runs on request only; the caller keeps the result until a source file changes.
    /// </summary>
    public async Task<XamlRepeatedValuesResult> FindXamlRepeatedValuesAsync(XamlRepeatedValuesRequest request, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var gathered = await GatherXamlFilesAsync(request.Overlays, request.ProjectPath, false, cancellationToken).ConfigureAwait(false);
        if (gathered.Status is { } status) return new(request.Generation, false, [], 0, 0, clock.ElapsedMilliseconds, Status: status);
        var input = new XamlCleanupInput(gathered.Models, gathered.Files, XamlCleanupSources.Read([], cancellationToken), gathered.Limits, gathered.Scope);
        var (groups, truncated, found) = await Task.Run(() => XamlRepeatedValues.Find(input, request.MinimumOccurrences, request.MaximumGroups, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        var limits = gathered.Limits.Concat(found).ToList();
        var unread = gathered.Files.Count(file => file.Text is null);
        if (unread > 0) limits.Insert(0, unread == 1 ? "1 XAML file could not be read" : $"{unread} XAML files could not be read");
        _repeatedWithResources = groups.Where(group => group.ResourceKey is not null).ToArray();
        return new(request.Generation, true, groups, gathered.Files.Length, gathered.Models.Length, clock.ElapsedMilliseconds, truncated, limits);
    }

    /// <summary>The edit for chosen repeated values, computed against the open buffers and the files on disk as they are now.</summary>
    public async Task<XamlRefactoringResult> EditXamlRepeatedValuesAsync(XamlRepeatedValueEditRequest request, CancellationToken cancellationToken)
    {
        var overlays = new Dictionary<string, XamlDocumentOverlay>(StringComparer.OrdinalIgnoreCase);
        foreach (var overlay in request.Overlays ?? []) overlays[Path.GetFullPath(overlay.Path)] = overlay;
        var paths = request.Occurrences.Where(index => index >= 0 && index < request.Group.Occurrences.Count).Select(index => request.Group.Occurrences[index].Path)
            .Concat(request.Group.Targets.Where(target => target.Id == request.TargetId).Select(target => target.Path).OfType<string>())
            .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var texts = new Dictionary<string, (string Text, long Version)?>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (overlays.TryGetValue(path, out var open))
            {
                texts[path] = (open.Text, open.Version);
                continue;
            }
            var read = await ReadBoundedTextAsync(path, CleanupFileCharacters, cancellationToken).ConfigureAwait(false);
            texts[path] = read.Text is { } text ? (text, 0) : null;
        }
        return await Task.Run(() => XamlRefactorings.ApplyRepeatedValues(request, path => texts.GetValueOrDefault(Path.GetFullPath(path)), cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// "Use resource 'Key'" for a literal at the caret that equals a resource in reach, and "…everywhere (n)" when the last search found
    /// places that can use the same resource.
    /// </summary>
    private IEnumerable<XamlRefactoringOffer> RepeatedValueOffers(XamlRefactoringInput input, CancellationToken token)
    {
        var uses = XamlRefactorings.UseResourceOffers(input, token);
        foreach (var use in uses) yield return use.Offer;
        foreach (var use in uses)
        {
            var group = _repeatedWithResources.FirstOrDefault(group => group.Kind == use.Kind && group.Value == use.Value);
            if (group?.Targets.FirstOrDefault(target => target.ExistingKey == use.Key) is not { } target) continue;
            int count = group.Occurrences.Count - target.Excluded.Select(exclusion => exclusion.Occurrence).Distinct().Count()
                - group.Occurrences.Count(occurrence => occurrence.Excluded is not null);
            if (count >= 2) yield return new(XamlRepeatedValueKinds.Everywhere(use.Kind, use.Value, use.Key), $"Use resource '{use.Key}' everywhere ({count})");
        }
    }
}
