using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
using WorkspaceDiagnostic = WpfStudio.Contracts.WorkspaceDiagnostic;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    private const int DiskDocumentCharacters = 2_000_000;
    private const int DiskRefreshCharacters = 16_000_000;

    internal sealed record BatchCacheKey(ProjectId Project, string Path, string Hash, string Resources);
    internal sealed record BatchAnalysis(WorkspaceDiagnostic[] Diagnostics, bool Complete, string? Status);
    internal sealed record DiskText(string? Text, string State, string? Status = null);

    private void ResetProjectAnalysis()
    {
        AssertGateHeld();
        _ownership.Reset();
        _disk.Reset();
        _batchCache.Clear();
        _projectDiagnostics.Reset();
    }

    private void CaptureDiskDocuments(IEnumerable<Project> projects)
    {
        AssertGateHeld();
        foreach (var group in projects.SelectMany(project => project.Documents)
                     .Where(document => document.FilePath is { } path && !IsGenerated(path)
                         && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                     .GroupBy(document => Path.GetFullPath(document.FilePath!), StringComparer.OrdinalIgnoreCase))
            _disk.Documents[group.Key] = group.Select(document => document.Id).ToArray();
    }

    /// <summary>
    /// Reconciles known closed C# documents without registering replay buffers. Missing files
    /// retain their document identity with empty text so recreation can recover without reload.
    /// Paths name files something says changed, and their XAML contexts are withheld until they are read. With no paths
    /// this verifies every known file. Nothing says those changed, so until it finds a difference a verification
    /// withholds nothing and reports no change. Either continues on the next call when its budget runs out;
    /// <see cref="WorkspaceRpcExtensions.RefreshAllDiskDocumentsAsync(IWorkspaceRpc, CancellationToken)"/> runs a verification to its end.
    /// </summary>
    public async Task<RefreshDiskDocumentsResult> RefreshDiskDocumentsAsync(RefreshDiskDocumentsRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int maximum = Math.Clamp(request.MaximumFiles, 1, 2048);
        if (request.Paths is { Count: > 16384 }) return new(false, false, 0, true, "Too many model paths were requested for one refresh.");
        var requested = request.Paths?.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        await _disk.RefreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Solution solution;
            long revision;
            HashSet<string> pending;
            HashSet<string> verifying;
            Dictionary<string, DocumentId[]> documents;
            string[] selected;
            Dictionary<string, FileChangeStamp> stamps;
            lock (_gate)
            {
                if (CurrentSolution is null) return new(false, false, 0, false, "The language workspace is unavailable.");
                solution = _pages.Authored ?? CurrentSolution;
                revision = SemanticRevision;
                documents = new(_disk.Documents, StringComparer.OrdinalIgnoreCase);
                stamps = new(_disk.Stamps, StringComparer.OrdinalIgnoreCase);
                pending = new(_disk.Pending.Where(path => !_documents.IsOpen(path)), StringComparer.OrdinalIgnoreCase);
                verifying = new(_disk.Verifying.Where(path => !_documents.IsOpen(path)), StringComparer.OrdinalIgnoreCase);
                if (requested is not null)
                    pending.UnionWith(requested.Where(path => documents.ContainsKey(path) && !_documents.IsOpen(path)));
                else if (pending.Count == 0 && verifying.Count == 0)
                    verifying.UnionWith(documents.Keys.Where(path => !_documents.IsOpen(path)));
                // Rotate even targeted requests, so a repeated over-budget request cannot
                // permanently starve later paths in a large project.
                var priority = requested?.ToHashSet(StringComparer.OrdinalIgnoreCase);
                selected = (requested is null ? pending.Union(verifying, StringComparer.OrdinalIgnoreCase) : pending)
                    .OrderBy(path => priority?.Contains(path) == true ? 0 : pending.Contains(path) ? 1 : 2)
                    .ThenBy(path => _disk.Cursor is null || StringComparer.OrdinalIgnoreCase.Compare(path, _disk.Cursor) > 0 ? 0 : 1)
                    .ThenBy(path => path, StringComparer.OrdinalIgnoreCase).Take(maximum).ToArray();
            }

            var reads = new Dictionary<string, DiskText>(StringComparer.OrdinalIgnoreCase);
            var readStamps = new Dictionary<string, FileChangeStamp>(StringComparer.OrdinalIgnoreCase);
            int unchanged = 0;
            string? last = null;
            var updated = solution;
            var rewritten = new HashSet<ProjectId>();
            int total = 0;
            foreach (var path in selected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Defer to the next sweep chunk instead of falsely classifying a valid file as
                // oversized merely because earlier files consumed this call's aggregate budget.
                if (DiskRefreshCharacters - total < DiskDocumentCharacters) break;
                last = path;
                // Taken before the text is read, so that a write in between gives the file another stamp than the one kept here.
                var takenUtc = DateTime.UtcNow;
                var stamp = FileChangeStamp.Of(path);
                // A file something says changed is read whatever its stamp says.
                if (!pending.Contains(path) && stamp is { } current && stamps.TryGetValue(path, out var known) && known == current)
                {
                    verifying.Remove(path);
                    unchanged++;
                    continue;
                }
                int available = DiskDocumentCharacters;
                var read = await ReadBoundedTextAsync(path, available, cancellationToken, codePageSource: path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ConfigureAwait(false);
                reads.Add(path, read);
                if (read.Text is not null && stamp is { } taken && taken.IsSettled(takenUtc)) readStamps[path] = taken;
                pending.Remove(path);
                verifying.Remove(path);
                if (read.State == "TooLarge") total += available;
                if (read.Text is { } text)
                {
                    total += text.Length;
                    var replacement = SourceText.From(text);
                    // Roslyn drops text it can reload, so text not in memory now says nothing about the disk. Replacing
                    // those documents regardless discards every compilation that used them.
                    foreach (var id in documents[path])
                        if (updated.GetDocument(id) is { } document
                            && !(await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ContentEquals(replacement))
                        {
                            updated = updated.WithDocumentText(id, replacement, PreservationMode.PreserveIdentity);
                            rewritten.Add(id.ProjectId);
                        }
                }
                else if (read.State == "Missing")
                {
                    foreach (var id in documents[path])
                        if (updated.GetDocument(id) is { } document
                            && (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).Length != 0)
                        {
                            updated = updated.WithDocumentText(id, SourceText.From(""), PreservationMode.PreserveIdentity);
                            rewritten.Add(id.ProjectId);
                        }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            RefreshDiskDocumentsResult result;
            lock (_gate)
            {
                if (!ReferenceEquals(solution, _pages.Authored) || revision != SemanticRevision)
                    return new(false, false, 0, false, "Project types changed during disk refresh; retry with the current buffers.");
                bool changed = !ReferenceEquals(solution, updated) || !_disk.Pending.SetEquals(pending);
                foreach (var (path, read) in reads)
                {
                    if (read.Text is not null) changed |= _disk.Unavailable.Remove(path);
                    else
                    {
                        string reason = read.Status ?? "A model source file is unavailable.";
                        changed |= !_disk.Unavailable.TryGetValue(path, out var old) || old != reason;
                        _disk.Unavailable[path] = reason;
                    }
                }
                foreach (var path in reads.Keys)
                {
                    if (readStamps.TryGetValue(path, out var stamp)) _disk.Stamps[path] = stamp;
                    else _disk.Stamps.Remove(path);
                }
                _disk.Pending.Clear();
                _disk.Pending.UnionWith(pending);
                _disk.Verifying.Clear();
                _disk.Verifying.UnionWith(verifying);
                if (last is not null) _disk.Cursor = last;
                if (changed)
                {
                    SetAuthoredSolution(updated);
                    ProjectsChanged(updated, rewritten, declarations: true);
                    SemanticsChanged();
                }
                // A verification interrupted by a targeted refresh is not that refresh's work, and a later verification continues it.
                int remaining = requested is null ? pending.Count + verifying.Count : pending.Count;
                if (requested is null && remaining == 0) _disk.LastVerified = System.Diagnostics.Stopwatch.GetTimestamp();
                bool incomplete = remaining > 0 || _disk.Unavailable.Count > 0;
                result = new(true, changed, reads.Count + unchanged, incomplete, remaining > 0
                    ? $"Model refresh is incomplete; {remaining} known files remain in this sweep. A subsequent refresh continues it."
                    : _disk.Unavailable.Count > 0 ? $"{_disk.Unavailable.Count} model source files are missing, unreadable, or exceed the read budget; affected XAML contexts are unavailable." : null,
                    PendingFiles: remaining);
            }
            bool pagesChanged = await RefreshPageProjectionSourcesAsync(request.Paths, cancellationToken).ConfigureAwait(false);
            await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
            return result with { Changed = result.Changed || pagesChanged };
        }
        finally { _disk.RefreshGate.Release(); }
    }

    public async Task<XamlProjectAnalysisResult> AnalyzeXamlProjectAsync(XamlProjectAnalysisRequest request,
        CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        int maximumFiles = Math.Clamp(request.MaximumFiles, 1, 512);
        int maximumFileCharacters = Math.Clamp(request.MaximumFileCharacters, 1, 1_000_000);
        int maximumTotalCharacters = Math.Clamp(request.MaximumTotalCharacters, 1, 8_000_000);
        int maximumDiagnostics = Math.Clamp(request.MaximumDiagnostics, 1, 2000);
        string? projectPath = request.ProjectPath is null ? null : Path.GetFullPath(request.ProjectPath);
        Solution solution;
        long revision;
        (Project Project, string Path)[] inventory;
        HashSet<ProjectId> unavailable;
        HashSet<string> ambiguous;
        lock (_gate)
        {
            revision = SemanticRevision;
            if (CurrentSolution is null) return new(request.Generation, revision, false, [], 0, Status: "The language workspace is unavailable.");
            if (_pages.Pending) return new(request.Generation, revision, false, [], 0, Status: "Current XAML fields are being synchronized.");
            solution = CurrentSolution;
            var projects = solution.Projects.Where(project => project.FilePath is not null
                && (projectPath is null || string.Equals(project.FilePath, projectPath, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (projects.Length == 0) return new(request.Generation, revision, false, [], 0, Status: "The requested project context is unavailable.");
            if (projects.Any(project => !_ownership.IsEvaluated(project.Id)))
                return new(request.Generation, revision, false, [], 0, Status: "Evaluated XAML ownership is unavailable; reload the workspace before project analysis.");
            unavailable = UnavailableModelProjects(solution);
            ambiguous = projects.GroupBy(project => project.FilePath!, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1)
                .Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            inventory = projects.SelectMany(project => _ownership.Files[project.Id].Select(path => (project, path)))
                .OrderBy(item => item.project.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.path, StringComparer.OrdinalIgnoreCase)
                .GroupBy(item => item.project.FilePath!, StringComparer.OrdinalIgnoreCase)
                .SelectMany(group => group.GroupBy(item => item.path, StringComparer.OrdinalIgnoreCase).Select(files => files.First()))
                .Select(item => (item.project, item.path)).ToArray();
        }

        var overlays = new Dictionary<string, XamlDocumentOverlay>(StringComparer.OrdinalIgnoreCase);
        long overlayCharacters = 0;
        if (request.Overlays is null || request.Overlays.Count > 2048)
            return new(request.Generation, revision, false, [], inventory.Length, true, "The open XAML overlay snapshot exceeds the request budget.");
        var ownedPaths = inventory.Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var overlay in request.Overlays)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = Path.GetFullPath(overlay.Path);
            // All-open snapshots may include documents from a different project scope.
            if (!ownedPaths.Contains(path)) continue;
            overlayCharacters += overlay.Text.Length;
            if (overlayCharacters > 16_000_000)
                return new(request.Generation, revision, false, [], inventory.Length, true, "The open XAML overlay snapshot exceeds the request budget.");
            if (overlays.TryGetValue(path, out var old) && (old.Version != overlay.Version || old.Text != overlay.Text))
                return new(request.Generation, revision, false, [], inventory.Length, Status: "Conflicting open XAML snapshots were supplied for one path.");
            overlays[path] = overlay;
        }

        ResourceSnapshot resources;
        try { resources = await CaptureXamlResourcesAsync(solution, inventory.Select(item => item.Project.Id).Distinct(),
            request.Overlays, cancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException exception) { return new(request.Generation, revision, false, [], inventory.Length, Status: exception.Message); }
        var files = new List<XamlFileAnalysisResult>();
        var compilations = new Dictionary<ProjectId, Compilation?>();
        int totalCharacters = 0, diagnosticCount = 0;
        bool truncated = inventory.Length > maximumFiles;
        bool incomplete = !resources.Complete;
        // The accessibility settings decide which findings are reported; a change to them is a new analysis of every file.
        var accessibility = Xaml.XamlAccessibilityOptions.Current;
        foreach (var (project, path) in inventory.Take(maximumFiles))
        {
            cancellationToken.ThrowIfCancellationRequested();
            overlays.TryGetValue(path, out var overlay);
            long? version = overlay?.Version;
            DiskText read;
            int remaining = maximumTotalCharacters - totalCharacters;
            if (remaining <= 0) read = new(null, "TooLarge", "The project XAML text budget was exhausted before this file could be analyzed.");
            else if (overlay is not null)
                read = overlay.Text.Length <= Math.Min(maximumFileCharacters, remaining) ? new(overlay.Text, "Read")
                    : new(null, "TooLarge", "The open XAML snapshot exceeds the file or remaining project text budget.");
            else if (resources.Texts.TryGetValue(path, out var content))
                read = content.Read.Text is { } captured && captured.Length > Math.Min(maximumFileCharacters, remaining)
                    ? new(null, "TooLarge", "The XAML snapshot exceeds the file or remaining project text budget.") : content.Read;
            else read = new(null, "TooLarge", "The resource snapshot file budget was exhausted before this file could be analyzed.");
            if (read.Text is null)
            {
                truncated |= read.State == "TooLarge";
                if (read.State == "TooLarge") totalCharacters += Math.Max(0, Math.Min(maximumFileCharacters, remaining));
                incomplete = true;
                files.Add(new(path, project.FilePath!, project.Name, version, null, read.State, [], read.Status));
                continue;
            }
            totalCharacters += read.Text.Length;
            string hash = TextHash(read.Text);
            if (unavailable.Contains(project.Id) || ambiguous.Contains(project.FilePath!))
            {
                incomplete = true;
                files.Add(new(path, project.FilePath!, project.Name, version, hash, "Unavailable", [], ambiguous.Contains(project.FilePath!)
                    ? "This project path has multiple target-framework contexts; select an unambiguous workspace configuration."
                    : "Model source refresh is incomplete for this project or a referenced project; type diagnostics are withheld until it recovers."));
                continue;
            }
            var key = new BatchCacheKey(project.Id, path, hash, resources.Fingerprint(project) + "|" + accessibility.Stamp);
            BatchAnalysis? analysis;
            lock (_gate) analysis = _batchCache.Find(key);
            try
            {
                if (analysis is null)
                {
                    if (!compilations.TryGetValue(project.Id, out var compilation))
                        compilations[project.Id] = compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
                    if (compilation is null)
                    {
                        incomplete = true;
                        files.Add(new(path, project.FilePath!, project.Name, version, hash, "Unavailable", [], "The project's type information is unavailable."));
                        continue;
                    }
                    // One extra diagnostic proves truncation; never cache an unbounded response.
                    var events = _xamlEvents.AnalyzeDetailed(path, read.Text, version ?? 0, compilation, 2001, cancellationToken);
                    var names = _xamlNames.AnalyzeDetailed(path, read.Text, version ?? 0, compilation, 2001, cancellationToken);
                    var context = resources.Context(project, path);
                    var diagnostics = _xamlSchema.AnalyzeBounded(path, read.Text, version ?? 0, compilation, 2001, cancellationToken)
                        .Concat(_xamlLanguage.AnalyzeBounded(path, read.Text, version ?? 0, compilation, 2001, cancellationToken, context))
                        .Concat(events.Diagnostics).Concat(names.Diagnostics).Concat(Xaml.XamlInspections.Analyze(path, read.Text, 2001, cancellationToken,
                            new(accessibility, compilation, context, cancellationToken))).Distinct().Take(2001)
                        .Select(diagnostic => diagnostic with { ProjectPath = project.FilePath, ProjectName = project.Name,
                            Message = diagnostic.Message.Length <= 2048 ? diagnostic.Message : diagnostic.Message[..2048] + "…" }).ToArray();
                    Xaml.XamlPageProjectionPage? page;
                    string? pageReadStatus;
                    lock (_gate)
                    {
                        page = _pages.Result?.Pages.FirstOrDefault(item => item.Input.ProjectId == project.Id
                            && item.Input.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
                        pageReadStatus = _pages.ReadStatuses.GetValueOrDefault(path);
                    }
                    analysis = new(diagnostics, events.IsComplete && names.IsComplete && page?.IsComplete != false && pageReadStatus is null,
                        JoinResourceStatus(JoinResourceStatus(JoinResourceStatus(events.Status, names.Status), resources.Status),
                            JoinResourceStatus(page?.Status, pageReadStatus)));
                    lock (_gate)
                        if (ReferenceEquals(solution, CurrentSolution) && revision == SemanticRevision) _batchCache.Add(key, analysis);
                }
                int room = maximumDiagnostics - diagnosticCount;
                var included = analysis.Diagnostics.Take(room).ToArray();
                bool diagnosticsOmitted = included.Length < analysis.Diagnostics.Length;
                truncated |= diagnosticsOmitted || !analysis.Complete;
                diagnosticCount += included.Length;
                files.Add(new(path, project.FilePath!, project.Name, version, hash, "Analyzed", included,
                    diagnosticsOmitted ? "Additional diagnostics were omitted because the project diagnostic budget was reached. " + analysis.Status : analysis.Status));
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
            {
                incomplete = true;
                files.Add(new(path, project.FilePath!, project.Name, version, hash, "Unavailable", [], $"XAML analysis could not complete ({exception.GetType().Name})."));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_pages.Pending || !ReferenceEquals(solution, CurrentSolution) || revision != SemanticRevision)
                return new(request.Generation, SemanticRevision, false, [], inventory.Length, Status: "Project types changed during XAML analysis; retry with the current buffers.");
            return new(request.Generation, revision, true, files, inventory.Length, truncated, truncated
                ? "Project XAML analysis has incomplete coverage; see each file's status for analysis limits or unsupported contexts."
                : incomplete ? "Some XAML files or project type contexts are unavailable; see each file's status." : null);
        }
    }

    // An unread model also invalidates projects that consume its symbols.
    private HashSet<ProjectId> UnavailableModelProjects(Solution solution)
    {
        AssertGateHeld();
        var result = new HashSet<ProjectId>();
        var graph = solution.GetProjectDependencyGraph();
        foreach (var path in _disk.Unavailable.Keys.Concat(_disk.Pending).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_documents.IsOpen(path) || !_disk.Documents.TryGetValue(path, out var documents)) continue;
            foreach (var projectId in documents.Select(document => document.ProjectId).Distinct())
            {
                if (solution.GetProject(projectId) is null) continue;
                result.Add(projectId);
                result.UnionWith(graph.GetProjectsThatTransitivelyDependOnThisProject(projectId));
            }
        }
        return result;
    }

    /// <summary>
    /// What the C# compiler assumes for a source file that is neither marked nor valid UTF-8: the system's ANSI code page, or
    /// Latin-1 where there is none.
    /// </summary>
    private static readonly Encoding LegacySourceEncoding = FindLegacySourceEncoding();
    private static Encoding FindLegacySourceEncoding()
    {
        try
        {
            if (CodePagesEncodingProvider.Instance.GetEncoding(0) is { CodePage: not (65001 or 1200 or 1201 or 12000 or 12001) } ansi) return ansi;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException) { }
        return Encoding.Latin1;
    }

    /// <param name="codePageSource">
    /// True for C# sources. The compiler builds a file that is not valid UTF-8 by reading it in a code page, so here it is read the
    /// same way; reported as unavailable instead, one such file, with only a "©" in a comment, withheld XAML analysis from its
    /// project and every project that depends on it. XAML states its own encoding and stays strict.
    /// </param>
    internal static async Task<DiskText> ReadBoundedTextAsync(string path, int maximumCharacters, CancellationToken cancellationToken, bool codePageSource = false)
    {
        try { return await ReadBoundedTextAsync(path, maximumCharacters, new UTF8Encoding(false, true), cancellationToken).ConfigureAwait(false); }
        catch (DecoderFallbackException) when (codePageSource)
        {
            try { return await ReadBoundedTextAsync(path, maximumCharacters, LegacySourceEncoding, cancellationToken).ConfigureAwait(false); }
            catch (DecoderFallbackException exception) { return new(null, "Unavailable", $"The source file could not be read ({exception.GetType().Name})."); }
        }
        catch (DecoderFallbackException exception) { return new(null, "Unavailable", $"The source file could not be read ({exception.GetType().Name})."); }
    }

    private static async Task<DiskText> ReadBoundedTextAsync(string path, int maximumCharacters, Encoding unmarked, CancellationToken cancellationToken)
    {
        try
        {
            // This reads files the moment they change, when the program that writes them may not be done.
            await using var stream = SharedFile.OpenRead(path, FileOptions.Asynchronous | FileOptions.SequentialScan, 8192);
            // UTF-32 needs four bytes per character; reject before allocating for much larger files.
            if (stream.Length > (long)maximumCharacters * 4 + 4) return new(null, "TooLarge", "The source file exceeds the text read budget.");
            // No encoding gives more characters than bytes, so a file no longer than the budget in bytes fits it: read it whole and
            // decode it once. Every Find References verifies each closed C# file of the solution this way, and reading through a
            // StreamReader cost five buffers and a copy per file (300 MB for 4,000 files).
            if (stream.Length <= maximumCharacters && await ReadToEndAsync(stream, cancellationToken).ConfigureAwait(false) is { } bytes)
            {
                var whole = DecodeLikeStreamReader(bytes, unmarked);
                return whole.Length <= maximumCharacters ? new(whole, "Read") : new(null, "TooLarge", "The source file exceeds the text read budget.");
            }
            stream.Position = 0;
            using var reader = new StreamReader(stream, unmarked, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
            var text = new StringBuilder(Math.Min(maximumCharacters, 8192));
            var buffer = new char[8192];
            while (true)
            {
                int read = await reader.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, maximumCharacters - text.Length + 1)), cancellationToken).ConfigureAwait(false);
                if (read == 0) return new(text.ToString(), "Read");
                if (text.Length + read > maximumCharacters) return new(null, "TooLarge", "The source file exceeds the text read budget.");
                text.Append(buffer, 0, read);
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        { return new(null, "Missing", "The evaluated source file is missing from disk."); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { return new(null, "Unavailable", $"The source file could not be read ({exception.GetType().Name})."); }
    }

    /// <summary>The stream's bytes from its position to its end, or null when it holds more than its length said (it grew while read).</summary>
    private static async Task<byte[]?> ReadToEndAsync(FileStream stream, CancellationToken cancellationToken)
    {
        var bytes = new byte[stream.Length];
        int read = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (read < bytes.Length) return bytes[..read];
        return await stream.ReadAsync(new byte[1], cancellationToken).ConfigureAwait(false) == 0 ? bytes : null;
    }

    /// <summary>
    /// What <see cref="StreamReader"/> reads from these bytes with <paramref name="unmarked"/> and byte order mark detection: a UTF-8,
    /// UTF-16 or UTF-32 mark chooses that encoding (which replaces invalid bytes), and without one <paramref name="unmarked"/> decodes
    /// the text, throwing <see cref="DecoderFallbackException"/> where it does.
    /// </summary>
    internal static string DecodeLikeStreamReader(byte[] bytes, Encoding unmarked)
    {
        var (encoding, mark) = bytes switch
        {
            [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
            [0xFF, 0xFE, 0, 0, ..] => (Encoding.UTF32, 4),
            [0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
            [0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8, 3),
            [0, 0, 0xFE, 0xFF, ..] => (new UTF32Encoding(bigEndian: true, byteOrderMark: true), 4),
            _ => (unmarked, 0),
        };
        return encoding.GetString(bytes, mark, bytes.Length - mark);
    }
}
