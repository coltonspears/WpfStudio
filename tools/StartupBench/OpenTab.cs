using WpfStudio.Contracts;
using WpfStudio.Core.Threading;

/// <summary>
/// One editor tab: when it asks the worker for something, and when it throws an answer away and asks again, follow EditorViewModel.
/// The first synchronization of a file announces a model change, so opening several tabs has them analyzed more than once.
/// </summary>
internal sealed class OpenTab(Session session, string label, string path, string text, string project)
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(350);
    private readonly SerialDebouncedWork _analysis = new(session.Token);
    private readonly SerialDebouncedWork _counting = new(session.Token);
    private long _semanticRevision;
    private int _analyses;
    private bool _countsDue;

    public string Label => label;
    public string Path => path;
    public string Text => text;
    public bool IsXaml { get; } = path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
    /// <summary>When the tab first showed diagnostics, and when it last did.</summary>
    public double? FirstResult { get; private set; }
    public double? LastResult { get; private set; }
    /// <summary>When the tab first showed reference counts.</summary>
    public double? FirstCounts { get; private set; }
    public int Analyses => Volatile.Read(ref _analyses);
    /// <summary>The compiler error codes of the last result, without messages or places.</summary>
    public IReadOnlyList<string> ErrorCodes { get; private set; } = [];

    public void Open()
    {
        if (IsXaml) session.Client.SemanticStateChanged += (_, _) => SemanticStateChanged();
        else
        {
            session.Client.NameProjectionChanged += (_, _) => SemanticStateChanged();
            session.Client.CSharpModelChanged += (_, changed) =>
            {
                if (!string.Equals(changed, System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) SemanticStateChanged();
            };
            session.Client.ProjectDiagnosticsChanged += (_, _) => session.Post(() => Analyze(debounce: false, countsChanged: false));
        }
        session.Post(() => Analyze(debounce: false));
    }

    private void SemanticStateChanged()
    {
        Interlocked.Increment(ref _semanticRevision);
        session.Post(() => Analyze(debounce: FirstResult is not null));
    }

    private void Analyze(bool debounce, bool countsChanged = true)
    {
        if (countsChanged) _countsDue = true;
        long revision = Volatile.Read(ref _semanticRevision);
        session.Timeline.Track(() => _analysis.RunAsync(debounce ? Debounce : TimeSpan.Zero, token => AnalyzeAsync(revision, token)));
    }

    private async Task AnalyzeAsync(long revision, CancellationToken token)
    {
        if (!session.Client.IsConnected) return;
        Interlocked.Increment(ref _analyses);
        bool IsCurrent() => !token.IsCancellationRequested && revision == Volatile.Read(ref _semanticRevision);
        IReadOnlyList<WorkspaceDiagnostic> diagnostics;
        if (IsXaml)
        {
            var synchronized = await session.Timeline.TimeAsync("tab: XAML synchronized", label, () => session.Client.UpdateDocumentAsync(new(path, text, 1, Analyze: false), token));
            if (synchronized.Version != 1 || !IsCurrent()) return;
            var result = await session.Timeline.TimeAsync("tab: XAML analyzed", label, () => session.Client.AnalyzeXamlAsync(new(path, text, 1, project, []), token));
            if (result.Status is { Length: > 0 } status) session.Timeline.Note($"{label}: {status}");
            diagnostics = result.Diagnostics;
        }
        else
        {
            var result = await session.Timeline.TimeAsync("tab: C# diagnostics", label, () => session.Client.UpdateDocumentAsync(new(path, text, 1), token));
            if (!result.Accepted || result.Version != 1) return;
            diagnostics = result.Diagnostics;
            await session.Timeline.TimeAsync("tab: C# colours and hints", label, () => session.Client.GetEditorDecorationsAsync(new(path, 1), token));
        }
        if (!IsCurrent()) return;
        LastResult = session.Timeline.Now;
        FirstResult ??= LastResult;
        ErrorCodes = diagnostics.Where(diagnostic => diagnostic.Severity == "Error").Select(diagnostic => diagnostic.Id).ToArray();
        if (IsXaml || !_countsDue) return;
        _countsDue = false;
        Count(attempt: 0);
    }

    private void Count(int attempt)
    {
        // The first counts have no typing before them to wait for.
        var delay = TimeSpan.FromMilliseconds(FirstCounts is not null ? 1500 : attempt == 0 ? 0 : 300);
        session.Timeline.Track(() => _counting.ScheduleBackgroundAsync(delay, async token =>
        {
            try
            {
                await session.Timeline.TimeAsync("tab: references counted", label, () => session.Client.GetCodeLensAsync(new(path, 1), token));
                if (!token.IsCancellationRequested) FirstCounts ??= session.Timeline.Now;
            }
            // The worker turns requests away while it synchronizes buffers and XAML fields.
            catch (Exception) when (!token.IsCancellationRequested && attempt < 2)
            {
                session.Post(() => Count(attempt + 1));
            }
        }));
    }
}
