using System.Collections.Concurrent;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Wpf;

public sealed record WpfItem(string Kind, string Name, string Path, int Line, string? Key = null)
{
    public string Display => $"{Kind}  ·  {Name}";
    public string TypeLabel => Kind switch { "ViewModel" => "View model", "UserControl" => "User control", "ResourceDictionary" => "Resource dictionary", "DataTemplate" => "Data template", "ControlTemplate" => "Control template", _ => Kind };
    public string FileLabel => $"{System.IO.Path.GetFileName(Path)} : {Line}";
}
public sealed record ResourceDeclaration(string Key, string Path, int Line, int ValueStart, int ValueLength, string Scope);
public sealed record ResourceUsage(string Key, string Path, int Line, int Start, int Length, bool IsDynamic, string? ResolvedPath, int? ResolvedDeclarationStart);
public sealed record WpfIndexSnapshot(IReadOnlyList<WpfItem> Items, IReadOnlyList<ResourceDeclaration> Resources, IReadOnlyList<ResourceUsage> Usages, IReadOnlyList<WorkspaceDiagnostic> Diagnostics, IReadOnlyDictionary<string, string> Texts)
{
    /// <summary>The namespaces each indexed file declares. Read once here, because XAML completion asks on every keystroke.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Namespaces
    {
        get => field ??= Texts.ToDictionary(text => text.Key, text => WpfFileScan.NamespacesIn(text.Value), StringComparer.OrdinalIgnoreCase);
        init;
    }
}

public sealed class WpfIndexService
{
    // What each file of the workspace said when it was last indexed.
    private readonly ConcurrentDictionary<string, WpfFileScan> _scans = new(StringComparer.OrdinalIgnoreCase);

    public async Task<WpfIndexSnapshot> IndexAsync(WorkspaceSnapshot workspace, IReadOnlyDictionary<string, string>? buffers = null, CancellationToken token = default)
    {
        var owned = workspace.Projects.SelectMany(project => project.Files.Where(file => !file.IsGenerated).Select(file => (project.ProjectPath, File: file)))
            .GroupBy(entry => entry.File.Path, StringComparer.OrdinalIgnoreCase)
            .Select(owners => (owners.First().File, Projects: (IReadOnlyList<string>)[.. owners.Select(owner => owner.ProjectPath).Distinct(StringComparer.OrdinalIgnoreCase)]))
            .ToArray();
        var scans = new WpfFileScan?[owned.Length];
        await Parallel.ForAsync(0, owned.Length, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) }, async (index, cancel) =>
        {
            if (IsIndexed(owned[index].File.Path)) scans[index] = await ScanAsync(owned[index].File.Path, buffers, cancel).ConfigureAwait(false);
        }).ConfigureAwait(false);

        var items = new List<WpfItem>();
        var diagnostics = new List<WorkspaceDiagnostic>();
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var namespaces = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var pages = new Dictionary<string, Page>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < owned.Length; index++)
        {
            var (file, projects) = owned[index];
            if (IsAsset(file.Path)) items.Add(new("Asset", file.Name, file.Path, 1));
            if (scans[index] is not { } scan) continue;
            texts[file.Path] = scan.Text;
            namespaces[file.Path] = scan.Namespaces;
            items.AddRange(scan.Items);
            if (scan.Broken is not null) diagnostics.Add(scan.Broken);
            if (scan.Markup is not null) pages[file.Path] = new(file.Path, scan.Markup, projects);
        }
        foreach (var path in _scans.Keys)
        {
            if (!texts.ContainsKey(path)) _scans.TryRemove(path, out _);
        }

        ResourceDeclaration[] declarations = [.. pages.Values.SelectMany(page => page.Markup.Declarations)];
        foreach (var repeated in declarations.GroupBy(declaration => (declaration.Path, declaration.Scope, declaration.Key)).Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
            diagnostics.Add(new("XAML002", $"Duplicate resource key '{repeated.Key}' in the same dictionary.", "Error", repeated.Path, repeated.Line, 1, repeated.ValueStart, repeated.ValueLength));

        var lookup = new ResourceLookup(pages, workspace);
        var usages = new List<ResourceUsage>();
        foreach (var page in pages.Values)
        {
            token.ThrowIfCancellationRequested();
            if (lookup.IsInCycle(page)) diagnostics.Add(new("XAML003", "Merged resource dictionaries contain a cycle.", "Error", page.Path, 1, 1, 0, 0));
            foreach (var reference in page.Markup.References)
            {
                var resolved = lookup.Find(page, reference);
                usages.Add(new(reference.Key, page.Path, reference.Line, reference.Start, reference.Length, reference.IsDynamic, resolved?.Path, resolved?.ValueStart));
                if (resolved is null && !reference.IsDynamic)
                    diagnostics.Add(new("XAML004", $"Resource '{reference.Key}' could not be resolved statically; it may be provided by a library or at runtime.", "Info", page.Path, reference.Line, 1, reference.Start, reference.Length));
            }
        }
        return new([.. items.OrderBy(item => item.Kind).ThenBy(item => item.Name)], declarations, usages, diagnostics, texts) { Namespaces = namespaces };
    }

    private static bool IsAsset(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".bmp" or ".jpg" or ".jpeg" or ".gif" or ".ico" or ".tif" or ".tiff" or ".svg" or ".ttf" or ".otf";

    private static bool IsIndexed(string path) => Path.GetExtension(path).ToLowerInvariant() is ".xaml" or ".cs";

    /// <summary>What the file says: as it was last read, unless it is open with another text or changed on the disk since. Null when it cannot be read.</summary>
    private async Task<WpfFileScan?> ScanAsync(string path, IReadOnlyDictionary<string, string>? buffers, CancellationToken token)
    {
        var known = _scans.GetValueOrDefault(path);
        FileChangeStamp? stamp = null;
        if (buffers?.GetValueOrDefault(path) is not { } text)
        {
            // Taken before the text is read: a write in between then shows as a change the next time.
            var taken = DateTime.UtcNow;
            stamp = FileChangeStamp.Of(path) is { } found && found.IsSettled(taken) ? found : null;
            if (known is not null && stamp is not null && known.Stamp == stamp) return known;
            try
            {
                text = await SharedFile.ReadAllTextAsync(path, token).ConfigureAwait(false);
            }
            catch (IOException)
            {
                return null;
            }
        }
        var scan = known is not null && known.Text == text ? known with { Stamp = stamp } : WpfFileScan.Of(path, text, stamp);
        _scans[path] = scan;
        return scan;
    }

    public IReadOnlyList<FileChange> RenameResource(WpfIndexSnapshot index, ResourceDeclaration resource, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName) || newName.Any(c => char.IsWhiteSpace(c) || "{}\"'<>,=&".Contains(c))) throw new ArgumentException("Use a nonempty resource key without whitespace or markup characters.");
        if (index.Resources.Any(r => r.Path == resource.Path && r.Scope == resource.Scope && r.Key == newName)) throw new InvalidOperationException("That key already exists in the same scope.");
        var changes = new Dictionary<string, List<TextEdit>>(StringComparer.OrdinalIgnoreCase) { [resource.Path] = [new(resource.ValueStart, resource.ValueLength, newName)] };
        foreach (var usage in index.Usages.Where(u => u.ResolvedPath == resource.Path && u.ResolvedDeclarationStart == resource.ValueStart))
        {
            if (!changes.TryGetValue(usage.Path, out var edits)) changes[usage.Path] = edits = [];
            edits.Add(new(usage.Start, usage.Length, newName));
        }
        return changes.Select(c => new FileChange(c.Key, index.Texts[c.Key], WorkspaceEditTransaction.ApplyTextEdits(index.Texts[c.Key], c.Value), $"Rename resource {resource.Key} → {newName}")).ToArray();
    }

    public static int LineAt(string text, int offset) => text.AsSpan(0, Math.Clamp(offset, 0, text.Length)).Count('\n') + 1;

    /// <summary>A XAML file with the projects it belongs to.</summary>
    private sealed record Page(string Path, WpfMarkup Markup, IReadOnlyList<string> Projects);

    /// <summary>Finds the declaration a key means, as far as the markup of the workspace alone can tell.</summary>
    private sealed class ResourceLookup(Dictionary<string, Page> pages, WorkspaceSnapshot workspace)
    {
        // Every page that uses a theme's key searches the same dictionaries for it.
        private readonly Dictionary<(ResourceScope Scope, string Key), ResourceDeclaration?> _found = [];
        private readonly ILookup<string, ResourceScope> _applications = pages.Values.Where(page => page.Markup.ApplicationResources is not null)
            .SelectMany(page => page.Projects.Select(project => (Project: project, Resources: page.Markup.ApplicationResources!)))
            .ToLookup(entry => entry.Project, entry => entry.Resources, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string[]> _merged = pages.Values.ToDictionary(page => page.Path,
            page => page.Markup.Sources.Select(source => FindDictionary(page, source, workspace)).OfType<string>().ToArray(), StringComparer.OrdinalIgnoreCase);

        public ResourceDeclaration? Find(Page page, ResourceReference reference)
        {
            for (var scopes = reference.Scopes; scopes is not null; scopes = scopes.Outer)
            {
                if (Find(scopes.Nearest, reference.Key) is { } near) return near;
            }
            // A linked control can run under different Applications. Its local resources remain safe to resolve,
            // but choosing an arbitrary owner's application resources could rename the wrong key.
            return page.Projects.Count == 1 ? _applications[page.Projects[0]].Select(resources => Find(resources, reference.Key)).FirstOrDefault(declaration => declaration is not null) : null;
        }

        public bool IsInCycle(Page page) => _merged[page.Path].Length > 0 && Reaches(page.Path, page.Path, new(StringComparer.OrdinalIgnoreCase));

        private bool Reaches(string start, string current, HashSet<string> visited) =>
            visited.Add(current) && _merged.TryGetValue(current, out var merged) && merged.Any(path => string.Equals(path, start, StringComparison.OrdinalIgnoreCase) || Reaches(start, path, visited));

        private ResourceDeclaration? Find(ResourceScope scope, string key)
        {
            if (_found.TryGetValue((scope, key), out var known)) return known;
            return _found[(scope, key)] = Search(scope, key, []);
        }

        private ResourceDeclaration? Search(ResourceScope scope, string key, HashSet<ResourceScope> visited)
        {
            if (!visited.Add(scope)) return null;
            if (scope.Keys is not null && scope.Keys.TryGetValue(key, out var direct)) return direct;
            foreach (var within in scope.Within)
            {
                if (Search(within, key, visited) is { } nested) return nested;
            }
            return scope.Source is { } source && FindDictionary(pages[scope.Path], source, workspace) is { } path && pages.TryGetValue(path, out var other) ? Search(other.Markup.Root, key, visited) : null;
        }

        private static string? FindDictionary(Page page, string source, WorkspaceSnapshot workspace)
        {
            try
            {
                source = Uri.UnescapeDataString(source.Replace("pack://application:,,,", "", StringComparison.OrdinalIgnoreCase));
                var component = source.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
                if (component >= 0)
                {
                    var assembly = source[..component].TrimStart('/');
                    var matches = workspace.Projects.Where(project => string.Equals(project.AssemblyName ?? project.Name, assembly, StringComparison.OrdinalIgnoreCase)).ToArray();
                    return matches.Length == 1 ? Under(matches[0].ProjectPath, source[(component + 11)..]) : null;
                }
                if (Uri.TryCreate(source, UriKind.Absolute, out _)) return null;
                if (!source.StartsWith('/')) return Under(page.Path, source);
                return page.Projects.Count == 1 ? Under(page.Projects[0], source) : null;
            }
            catch (Exception exception) when (exception is ArgumentException or UriFormatException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
        }

        private static string Under(string file, string relative) => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, relative.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
    }
}
