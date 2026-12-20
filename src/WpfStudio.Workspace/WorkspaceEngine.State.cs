using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.Completion;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;
using WorkspaceDiagnostic = WpfStudio.Contracts.WorkspaceDiagnostic;

namespace WpfStudio.Workspace;

// One lock on purpose. These groups are cohesive, but no request reads just one of them: GetDocument needs the page state, a buffer
// version and the solution to agree, an edit replaces all three and invalidates the caches in one step, and a diagnostics pass may only
// start for the solution that is current. With a lock per group each of those would take several locks in one order or see a mix of
// two generations, so the groups share _gate and check it in Debug.
public sealed partial class WorkspaceEngine
{
    private readonly object _gate = new();
    private readonly SyncedDocuments _documents;
    private readonly WorkspaceLifetime _lifetime;
    private readonly PageProjectionState _pages;
    private readonly DiskModelState _disk;
    private readonly XamlOwnership _ownership;
    private readonly XamlBatchCache _batchCache;
    private readonly ProjectDiagnosticsState _projectDiagnostics;
    private readonly LatestRequestEntries<CompletionItem> _completions;
    private readonly LatestRequestEntries<CodeAction> _codeActions;
    private readonly CodeLensCounts _codeLensCounts;

    public WorkspaceEngine()
    {
        _documents = new(_gate);
        _lifetime = new(_gate);
        _pages = new(_gate);
        _disk = new(_gate);
        _ownership = new(_gate);
        _batchCache = new(_gate);
        _projectDiagnostics = new(_gate);
        _completions = new(_gate);
        _codeActions = new(_gate);
        _codeLensCounts = new(_gate);
    }

    // What requests answer from, and the generation every snapshot of it is checked against.
    private Solution? CurrentSolution
    {
        get
        {
            AssertGateHeld();
            return field;
        }
        set
        {
            AssertGateHeld();
            field = value;
        }
    }

    private long SemanticRevision
    {
        get
        {
            AssertGateHeld();
            return field;
        }
        set
        {
            AssertGateHeld();
            field = value;
        }
    }

    // Typing filters the open popup without asking for a new list, so what describes its entries has to outlive the edits that clear _completions.
    private OpenCompletionList? OpenCompletions
    {
        get
        {
            AssertGateHeld();
            return field;
        }
        set
        {
            AssertGateHeld();
            field = value;
        }
    }

    private void AssertGateHeld() => Debug.Assert(Monitor.IsEntered(_gate));

    // A change in any file can change the semantic context of a completion. Reference counts need less:
    // an edit that left declarations alone can only change the counts of the names it added or removed.
    private void SemanticsChanged(IReadOnlyCollection<string>? changedNames = null)
    {
        SemanticRevision++;
        _completions.Clear();
        _batchCache.Clear();
        if (changedNames is null) _codeLensCounts.Clear();
        else _codeLensCounts.NamesChanged(changedNames);
    }

    private sealed record OpenCompletionList(Document Document, Dictionary<string, CompletionItem> Items);
    private readonly record struct CountedReferences(int References, int XamlReferences, string? XamlName);

    internal abstract class GatedState(object gate)
    {
        protected void Held() => Debug.Assert(Monitor.IsEntered(gate));
    }

    /// <summary>The buffers the client synchronized. One entry per path, so a version always identifies its text.</summary>
    private sealed class SyncedDocuments(object gate) : GatedState(gate)
    {
        private readonly Dictionary<string, (long Version, string Text)> _open = new(StringComparer.OrdinalIgnoreCase);

        public bool IsOpen(string path)
        {
            Held();
            return _open.ContainsKey(path);
        }

        public long? OpenVersion(string path)
        {
            Held();
            return _open.TryGetValue(path, out var document) ? document.Version : null;
        }

        /// <summary>A document the client has not opened is at version 0.</summary>
        public long Version(string path) => OpenVersion(path) ?? 0;

        public string? Text(string path)
        {
            Held();
            return _open.TryGetValue(path, out var document) ? document.Text : null;
        }

        public void Set(string path, long version, string text)
        {
            Held();
            _open[path] = (version, text);
        }

        public void Remove(string path)
        {
            Held();
            _open.Remove(path);
        }

        public void Clear()
        {
            Held();
            _open.Clear();
        }

        public Dictionary<string, long> Versions()
        {
            Held();
            return _open.ToDictionary(pair => pair.Key, pair => pair.Value.Version, StringComparer.OrdinalIgnoreCase);
        }

        public XamlDocumentOverlay[] XamlOverlays()
        {
            Held();
            return _open.Where(pair => pair.Key.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                .Select(pair => new XamlDocumentOverlay(pair.Key, pair.Value.Text, pair.Value.Version)).ToArray();
        }
    }

    /// <summary>The MSBuild workspaces the engine owns and the loads replacing them.</summary>
    private sealed class WorkspaceLifetime(object gate) : GatedState(gate)
    {
        private Microsoft.CodeAnalysis.Workspace? _current;
        // Only ever exchanged whole and compared with nothing, so it needs no lock.
        private Acquired? _prepared;
        private int _loadsInProgress;
        private bool _loadAttempted;
        private bool _inventoryReady;

        public bool IsLoading
        {
            get
            {
                Held();
                return _loadsInProgress != 0;
            }
        }

        /// <summary>The published solution is a saved one, and project files changed after it was saved.</summary>
        public bool IsModelOutOfDate
        {
            get
            {
                Held();
                return field;
            }
            set
            {
                Held();
                field = value;
            }
        }

        public bool IsInventoryMissing
        {
            get
            {
                Held();
                return _loadsInProgress != 0 || _loadAttempted && !_inventoryReady;
            }
        }

        public void BeginLoad()
        {
            Held();
            _loadAttempted = true;
            BeginRefresh();
        }

        public void BeginRefresh()
        {
            Held();
            _inventoryReady = false;
            _loadsInProgress++;
        }

        public void InventoryPublished(bool ready)
        {
            Held();
            _inventoryReady = ready;
        }

        public void EndLoad()
        {
            Held();
            _loadsInProgress--;
        }

        // Returned for the caller to dispose: closing a workspace does not belong under the lock.
        public Microsoft.CodeAnalysis.Workspace? ReplaceWorkspace(Microsoft.CodeAnalysis.Workspace? next)
        {
            Held();
            var previous = _current;
            _current = next;
            return previous;
        }

        public Acquired? ExchangePrepared(Acquired? next) => Interlocked.Exchange(ref _prepared, next);
    }

    private sealed class PageProjectionState(object gate) : GatedState(gate)
    {
        // Serializes builds; it is awaited, so never while the gate is held.
        public SemaphoreSlim BuildGate { get; } = new(1, 1);

        // Authored buffers and actual MSBuild documents are the inputs. Editor-derived page
        // partials exist only in CurrentSolution, never in the workspace or on disk.
        public Solution? Authored
        {
            get
            {
                Held();
                return field;
            }
            set
            {
                Held();
                field = value;
            }
        }

        public XamlPageSemanticProjectionResult? Result
        {
            get
            {
                Held();
                return field;
            }
            private set
            {
                Held();
                field = value;
            }
        }

        // The authored solution Result was built from. While it is still the authored solution, only page texts can have changed.
        public Solution? ResultAuthored
        {
            get
            {
                Held();
                return field;
            }
            private set
            {
                Held();
                field = value;
            }
        }

        public bool Pending
        {
            get
            {
                Held();
                return field;
            }
            private set
            {
                Held();
                field = value;
            }
        }

        public long Epoch
        {
            get
            {
                Held();
                return field;
            }
            private set
            {
                Held();
                field = value;
            }
        }

        public long LoadEpoch
        {
            get
            {
                Held();
                return field;
            }
            private set
            {
                Held();
                field = value;
            }
        }

        public Dictionary<string, string> Texts
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> ReadStatuses
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> NameStatuses
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        public void Invalidate()
        {
            Pending = true;
            Epoch++;
        }

        public void Published(XamlPageSemanticProjectionResult result, Solution authored)
        {
            Result = result;
            ResultAuthored = authored;
            Pending = false;
            NameStatuses.Clear();
        }

        public void Reset()
        {
            Authored = null;
            Result = null;
            ResultAuthored = null;
            Texts.Clear();
            ReadStatuses.Clear();
            NameStatuses.Clear();
            Pending = false;
            Epoch++;
            LoadEpoch++;
        }
    }

    /// <summary>The sweep that reconciles closed C# documents with what is on disk.</summary>
    private sealed class DiskModelState(object gate) : GatedState(gate)
    {
        // Serializes sweeps; it is awaited, so never while the gate is held.
        public SemaphoreSlim RefreshGate { get; } = new(1, 1);

        public Dictionary<string, DocumentId[]> Documents
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> Unavailable
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Files something says changed. Their projects' XAML contexts are withheld until these are read.</summary>
        public HashSet<string> Pending
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Files a verification has not reached yet. Nothing says these changed, so they withhold nothing.</summary>
        public HashSet<string> Verifying
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        public string? Cursor
        {
            get
            {
                Held();
                return field;
            }
            set
            {
                Held();
                field = value;
            }
        }

        /// <summary>When a verification last reached every known file.</summary>
        public long LastVerified
        {
            get
            {
                Held();
                return field;
            }
            set
            {
                Held();
                field = value;
            }
        }

        public void Settled(string path)
        {
            Unavailable.Remove(path);
            Pending.Remove(path);
            Verifying.Remove(path);
        }

        public void Reset()
        {
            Documents.Clear();
            Unavailable.Clear();
            Pending.Clear();
            Verifying.Clear();
            Cursor = null;
            LastVerified = 0;
        }
    }

    // Neither replayed open buffers nor fallback directory listings define
    // project ownership: these inventories come from the evaluated workspace only.
    private sealed class XamlOwnership(object gate) : GatedState(gate)
    {
        public Dictionary<ProjectId, string[]> Files
        {
            get
            {
                Held();
                return field;
            }
        } = [];

        public Dictionary<ProjectId, ResourceInventory> Resources
        {
            get
            {
                Held();
                return field;
            }
        } = [];

        public HashSet<ProjectId> Unavailable
        {
            get
            {
                Held();
                return field;
            }
        } = [];

        public Dictionary<string, HashSet<ProjectId>> Owners
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        public bool IsEvaluated(ProjectId project) => !Unavailable.Contains(project) && Files.ContainsKey(project);

        // Owners stay until the next solution replaces them.
        public void Reset()
        {
            Files.Clear();
            Resources.Clear();
            Unavailable.Clear();
        }
    }

    /// <summary>Bounded results of batch XAML analysis, which only ever adds them for the current revision.</summary>
    internal sealed class XamlBatchCache(object gate) : GatedState(gate)
    {
        // One scan analyzes up to 512 files, so a smaller cache could never answer a whole repeated scan.
        internal const int Capacity = 512;
        // Least recently used first. Evicting the oldest entry instead made a full scan of 512 files after one change miss every
        // file: each file analyzed again evicted the next one the scan was about to ask for. A scan that finds an entry moves it
        // to the end, so the entries a change replaced are the ones that go.
        private readonly Dictionary<BatchCacheKey, LinkedListNode<(BatchCacheKey Key, BatchAnalysis Analysis)>> _entries = [];
        private readonly LinkedList<(BatchCacheKey Key, BatchAnalysis Analysis)> _order = new();
        private int _diagnostics;

        public int Count
        {
            get
            {
                Held();
                return _entries.Count;
            }
        }

        public BatchAnalysis? Find(BatchCacheKey key)
        {
            Held();
            if (!_entries.TryGetValue(key, out var node)) return null;
            _order.Remove(node);
            _order.AddLast(node);
            return node.Value.Analysis;
        }

        public void Clear()
        {
            Held();
            _entries.Clear();
            _order.Clear();
            _diagnostics = 0;
        }

        public void Add(BatchCacheKey key, BatchAnalysis analysis)
        {
            Held();
            if (_entries.Remove(key, out var replaced))
            {
                _order.Remove(replaced);
                _diagnostics -= replaced.Value.Analysis.Diagnostics.Length;
            }
            while (_order.First is { } oldest && (_entries.Count >= Capacity || _diagnostics + analysis.Diagnostics.Length > 8192))
            {
                _order.RemoveFirst();
                _entries.Remove(oldest.Value.Key);
                _diagnostics -= oldest.Value.Analysis.Diagnostics.Length;
            }
            _entries[key] = _order.AddLast((key, analysis));
            _diagnostics += analysis.Diagnostics.Length;
        }
    }

    private sealed class ProjectDiagnosticsState(object gate) : GatedState(gate)
    {
        public Dictionary<ProjectId, ProjectDiagnosticsPass> Passes
        {
            get
            {
                Held();
                return field;
            }
        } = [];

        public Dictionary<string, ReportedDiagnostics> Reported
        {
            get
            {
                Held();
                return field;
            }
        } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The errors of every project compiled so far, from the last pass that finished.</summary>
        public Dictionary<ProjectId, WorkspaceDiagnostic[]> Errors
        {
            get
            {
                Held();
                return field;
            }
        } = [];

        /// <summary>Projects whose errors may have changed since, and which change that was, so that a check knows when another came after it.</summary>
        public Dictionary<ProjectId, long> Due
        {
            get
            {
                Held();
                return field;
            }
        } = [];

        /// <summary>What each page last declared to C#. Null until the first projection, which is what the projects were loaded with.</summary>
        public Dictionary<(ProjectId Project, string Path), string>? PageDeclarations
        {
            get
            {
                Held();
                return field;
            }
            set
            {
                Held();
                field = value;
            }
        }

        /// <summary>Requests somebody is waiting for that need the processors more than a check does.</summary>
        public int Urgent
        {
            get
            {
                Held();
                return field;
            }
            set
            {
                Held();
                field = value;
            }
        }

        public bool IsChecking
        {
            get
            {
                Held();
                return field;
            }
            set
            {
                Held();
                field = value;
            }
        }

        public CancellationTokenSource Checks
        {
            get
            {
                Held();
                return field;
            }
            private set
            {
                Held();
                field = value;
            }
        } = new();

        private long _mark;
        private long _lastChange;
        private long _roundStarted;
        private long _roundEnded;
        private TimeSpan _rest;

        public void RoundStarted()
        {
            Held();
            if (_roundStarted == 0) _roundStarted = Stopwatch.GetTimestamp();
        }

        public void RoundEnded()
        {
            Held();
            if (_roundStarted == 0) return;
            _rest = Stopwatch.GetElapsedTime(_roundStarted);
            _roundEnded = Stopwatch.GetTimestamp();
            _roundStarted = 0;
        }

        /// <summary>
        /// How long to wait before checking: until the edits have paused, and after a round for as long as that round took, within a
        /// limit. An edit after a quiet spell is checked at once, and one after another never keep the machine busy more than half the time.
        /// </summary>
        public TimeSpan Wait(TimeSpan pause, TimeSpan longestRest)
        {
            Held();
            var settling = pause - Stopwatch.GetElapsedTime(_lastChange);
            var resting = (_rest < longestRest ? _rest : longestRest) - Stopwatch.GetElapsedTime(_roundEnded);
            return settling > resting ? settling : resting;
        }

        // A pass that finished stays valid for its compilation; one still running on what these projects were would only be discarded.
        public void MarkDue(IEnumerable<ProjectId> projects)
        {
            Held();
            _lastChange = Stopwatch.GetTimestamp();
            // An edit in the middle of a round ends it. What is left of it is part of the next one.
            RoundEnded();
            foreach (var project in projects)
            {
                Due[project] = ++_mark;
                if (!Passes.TryGetValue(project, out var pass) || pass.Diagnostics is not null) continue;
                try
                {
                    pass.Cancellation.Cancel();
                }
                catch (ObjectDisposedException) { }
                pass.Cancellation.Dispose();
                Passes.Remove(project);
            }
        }

        // Another load gives every project another identity; its file and name, which includes the framework, stay.
        private static (string? Path, string Name) Key(Project project) => (project.FilePath?.ToUpperInvariant(), project.Name);

        /// <summary>What is known about the projects of a solution that is about to be replaced.</summary>
        public Dictionary<(string? Path, string Name), WorkspaceDiagnostic[]> Checked(Solution? solution)
        {
            Held();
            var known = new Dictionary<(string? Path, string Name), WorkspaceDiagnostic[]>();
            foreach (var project in solution?.Projects ?? [])
                if (Errors.TryGetValue(project.Id, out var errors) || Due.ContainsKey(project.Id)) known[Key(project)] = errors ?? [];
            return known;
        }

        /// <summary>Takes that over for the solution that replaced it, where it stays listed until each of those projects is checked again.</summary>
        public void Restore(Solution solution, Dictionary<(string? Path, string Name), WorkspaceDiagnostic[]> known)
        {
            Held();
            var due = new List<ProjectId>();
            foreach (var project in solution.Projects)
                if (known.TryGetValue(Key(project), out var errors))
                {
                    Errors[project.Id] = errors;
                    due.Add(project.Id);
                }
            MarkDue(due);
        }

        public void Reset()
        {
            Checks.Cancel();
            Checks = new();
            IsChecking = false;
            Errors.Clear();
            Due.Clear();
            PageDeclarations = null;
            _roundStarted = 0;
            foreach (var pass in Passes.Values)
            {
                if (pass.Diagnostics is null)
                {
                    try
                    {
                        pass.Cancellation.Cancel();
                    }
                    catch (ObjectDisposedException) { }
                }
                pass.Cancellation.Dispose();
            }
            Passes.Clear();
            Reported.Clear();
        }
    }

    /// <summary>The reference counts last worked out for each file's declarations, and the names edits have touched since.</summary>
    private sealed class CodeLensCounts(object gate) : GatedState(gate)
    {
        internal sealed class File
        {
            public Dictionary<string, CountedReferences> Counts { get; } = new(StringComparer.Ordinal);
            public HashSet<string> ChangedNames { get; } = new(StringComparer.Ordinal);
            /// <summary>Declarations whose search ran out of the counting budget, with how long it had run.</summary>
            public Dictionary<string, TimeSpan> OutOfBudget { get; } = new(StringComparer.Ordinal);
            public long Edits { get; set; }
            public bool Complete { get; set; }
            public string? Status { get; set; }
        }

        private readonly Dictionary<string, File> _files = new(StringComparer.OrdinalIgnoreCase);

        public File For(string path)
        {
            Held();
            return _files.TryGetValue(path, out var file) ? file : _files[path] = new();
        }

        public bool IsCurrent(string path, File file)
        {
            Held();
            return _files.TryGetValue(path, out var current) && ReferenceEquals(current, file);
        }

        public void Clear()
        {
            Held();
            _files.Clear();
        }

        public void NamesChanged(IReadOnlyCollection<string> names)
        {
            Held();
            foreach (var file in _files.Values)
            {
                file.ChangedNames.UnionWith(names);
                file.Edits++;
            }
        }
    }

    /// <summary>The most recent request's entries only, with the solution snapshot each was computed from.</summary>
    private sealed class LatestRequestEntries<T>(object gate) : GatedState(gate)
    {
        private readonly ConcurrentDictionary<string, (Document Document, long Version, T Item)> _entries = new();
        private long _request;

        public long Begin()
        {
            Held();
            _entries.Clear();
            return ++_request;
        }

        public bool IsLatest(long request)
        {
            Held();
            return request == _request;
        }

        public string Add(Document document, long version, T item)
        {
            Held();
            var id = Guid.NewGuid().ToString("N");
            _entries[id] = (document, version, item);
            return id;
        }

        public void Clear()
        {
            Held();
            _entries.Clear();
        }

        // Takes no lock: whoever uses an entry checks its solution against the current one under the gate.
        public bool TryGet(string id, out (Document Document, long Version, T Item) entry) => _entries.TryGetValue(id, out entry);

        public bool Contains(string id)
        {
            Held();
            return _entries.ContainsKey(id);
        }
    }
}
