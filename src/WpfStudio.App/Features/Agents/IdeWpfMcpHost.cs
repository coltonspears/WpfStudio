using System.IO;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.App.Features.Inspection;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Core.Wpf;
using WpfStudio.Mcp.Tools;
using WpfStudio.Runtime.Design;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// What a view's preview is made from, as the shell knows it: the editor's text when the file is open, the project the
/// view belongs to, the configuration selected, and how that project's references are resolved.
/// </summary>
/// <param name="EditorText">The editor's text, unsaved edits included, or null when the file is not open.</param>
public sealed record AgentPreviewSource(string? EditorText, bool Unsaved, WorkspaceProject? Project, string Configuration,
    Func<CancellationToken, Task<PreviewReferenceSet>>? ResolveReferences);

/// <summary>What the WPF tools need from the shell. Every member is called on the UI thread.</summary>
public interface IAgentWpfShell
{
    InspectionViewModel LiveInspectionForAgent { get; }
    AgentPreviewSource PreviewSourceForAgent(string path);
}

/// <summary>
/// The IDE as the WPF tools see it. Calls arrive on server threads. Live XAML lives on the UI thread, so its calls are
/// carried there. The preview runs in a preview process of its own, started at the first render and stopped after a few
/// idle minutes: the designer's process holds the view the user is looking at, which an agent's render must not replace.
/// </summary>
public sealed class IdeWpfMcpHost(IUiDispatcher dispatcher, StudioMcpHost studio, SymbolPreferences symbols, PerfMonitor perf) : IWpfHost, IAsyncDisposable
{
    private static readonly TimeSpan IdleStop = TimeSpan.FromMinutes(5);
    private readonly object _gate = new();
    private PreviewClient? _preview;
    private CancellationTokenSource? _idle;
    private long _version;
    private bool _disposed;
    // MSBuild resolves a project's references in seconds; they change with a build, which the assembly's time shows.
    private ResolvedReferences? _references;
    private sealed record ResolvedReferences(string Key, PreviewReferenceSet References);

    private IAgentWpfShell Shell => studio.AttachedShell as IAgentWpfShell ?? throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");

    // ------------------------------------------------------------------ Preview

    public async Task<WpfRender> RenderAsync(WpfRenderCall call, CancellationToken cancellationToken)
    {
        string[] symbolPaths = [];
        var source = await OnUiAsync(() =>
        {
            symbolPaths = [.. symbols.Paths];
            return Task.FromResult(Shell.PreviewSourceForAgent(call.Path));
        }, cancellationToken).ConfigureAwait(false);
        string text = source.EditorText ?? await File.ReadAllTextAsync(call.Path, cancellationToken).ConfigureAwait(false);
        var project = source.Project;
        string? projectDirectory = project is null ? Path.GetDirectoryName(call.Path) : Path.GetDirectoryName(project.ProjectPath);
        string? assembly = project is null ? null : BuiltAssembly(project, source.Configuration);
        bool built = assembly is not null && File.Exists(assembly);
        string? viewType = ViewType(text);

        var catalog = await PreviewScenarioCatalog.LoadAsync(projectDirectory, call.Path, cancellationToken).ConfigureAwait(false);
        PreviewScenario? scenario = null;
        if (call.Scenario is { } wanted)
        {
            // Names are unique by exact spelling, so two may differ only in case: the exact one wins, and a caller's different
            // capitalisation still finds a name that has no such twin.
            scenario = (catalog.Scenarios.FirstOrDefault(s => s.Name.Equals(wanted, StringComparison.Ordinal))
                    ?? catalog.Scenarios.FirstOrDefault(s => s.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)))
                ?? throw new InvalidOperationException(catalog.Scenarios.Count == 0
                    ? $"The project declares no preview scenario for this view{(catalog.Path is { } file ? " in " + file : "")}{(catalog.Warnings.Count > 0 ? ": " + catalog.Warnings[0] : "")}. Omit scenario to render with the view's own design-time data."
                    : $"No scenario of this view is named '{wanted}'. Its scenarios are: {string.Join(", ", catalog.Scenarios.Select(s => s.Name))}.");
            if (scenario.ViewFactory is not null && call.Mode != XamlPreviewMode.Compiled)
                throw new InvalidOperationException($"The scenario '{scenario.Name}' creates the view from code, so it renders only in compiled mode. Pass mode compiled, after building the project.");
        }
        if (call.Mode == XamlPreviewMode.Compiled)
        {
            if (!built) throw new InvalidOperationException(project is null
                ? "The view belongs to no loaded project, so there is no build to load in compiled mode. Use source mode."
                : $"Compiled mode loads the project's last build, and {project.Name} has none for the {source.Configuration} configuration yet. Build it first (build_run), or use source mode.");
            if (string.IsNullOrEmpty(viewType)) throw new InvalidOperationException("Compiled mode loads the view's class, and its root element has no x:Class. Use source mode.");
        }

        PreviewReferenceSet? references = null;
        if (source.ResolveReferences is { } resolve)
        {
            string key = $"{project!.ProjectPath}|{source.Configuration}|{(built ? File.GetLastWriteTimeUtc(assembly!).Ticks : 0)}";
            if (Volatile.Read(ref _references) is { } cached && cached.Key == key) references = cached.References;
            else
            {
                try
                {
                    references = await resolve(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    references = new([], [], [$"Project references could not be resolved: {ex.Message}"]);
                }
                if (references.Warnings.Count == 0) Volatile.Write(ref _references, new(key, references));
            }
        }

        var mode = call.Mode == XamlPreviewMode.Compiled ? PreviewMode.Compiled : PreviewMode.Source;
        var request = new PreviewRequest(call.Path, text, Interlocked.Increment(ref _version), call.Width, call.Height, built || mode == PreviewMode.Compiled ? assembly : null,
            projectDirectory, mode, string.IsNullOrEmpty(viewType) ? null : viewType, "App.xaml", scenario, UseDesignTimeValues: true, SizeToRoot: call.SizeToRoot,
            ProjectAssetsPath: project?.ProjectAssetsPath, References: references, InferDesignData: true, SymbolDirectories: symbolPaths);
        var preview = Preview();
        PreviewSnapshot snapshot;
        try
        {
            snapshot = await preview.RenderAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("The preview did not finish rendering in time, so its process was stopped. A view whose constructors or bindings block cannot be previewed; call again to start a new preview process.");
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or InvalidOperationException))
        {
            throw new InvalidOperationException($"The XAML preview could not run: {ex.Message} The XAML designer (View > XAML Designer) shows the user the same view, and this error if it persists.", ex);
        }
        finally
        {
            StopWhenIdle(preview);
        }
        if (references?.Warnings is { Count: > 0 } warnings) snapshot = snapshot with { Diagnostics = [.. snapshot.Diagnostics, .. warnings.Take(5).Select(w => new PreviewDiagnostic(w, "Warning"))] };
        string description = mode == PreviewMode.Compiled ? $"Compiled preview: {viewType} from the last {source.Configuration} build of {project!.Name}, with its code-behind; unsaved edits are not in it"
            : built ? $"Source preview with the last {source.Configuration} build of {project!.Name} for its own types; code-behind and application startup do not run"
            : project is null ? "Source preview with framework controls only: the file belongs to no loaded project"
            : $"Source preview with framework controls only: {project.Name} has no {source.Configuration} build yet, so its own types and resources are missing. Build it for a faithful preview";
        return new(snapshot, source.EditorText is not null, source.Unsaved, description, [.. catalog.Scenarios.Select(s => s.Name)]);
    }

    private static string? BuiltAssembly(WorkspaceProject project, string configuration)
    {
        string? assembly = ProjectDiscovery.FindBuiltAssembly(project, configuration);
        if (assembly is not null && Directory.Exists(assembly)) assembly = Path.Combine(assembly, (project.AssemblyName ?? project.Name) + ".dll");
        return assembly;
    }

    /// <summary>The class a view's root declares with x:Class, which compiled mode activates.</summary>
    private static string? ViewType(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return (string?)XDocument.Load(reader).Root?.Attribute(XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml"));
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private PreviewClient Preview()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _idle?.Cancel();
            return _preview ??= new PreviewClient(perf: perf);
        }
    }

    /// <summary>Stops the preview process once no render has asked for it for a while; the next render starts a new one.</summary>
    private void StopWhenIdle(PreviewClient preview)
    {
        CancellationTokenSource idle;
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(_preview, preview)) return;
            _idle?.Cancel();
            _idle?.Dispose();
            _idle = idle = new CancellationTokenSource();
        }
        StopAfterAsync(preview, idle.Token).Forget();
    }

    private static async Task StopAfterAsync(PreviewClient preview, CancellationToken token)
    {
        try
        {
            await Task.Delay(IdleStop, token).ConfigureAwait(false);
            await preview.StopAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    // ------------------------------------------------------------------ Live XAML

    public Task<WpfLiveTree?> GetLiveTreeAsync(bool refresh, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.LiveInspectionForAgent.TreeForAgentAsync(refresh, cancellationToken), cancellationToken);

    public Task<WpfLiveElement?> InspectLiveAsync(string nodeId, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.LiveInspectionForAgent.InspectForAgentAsync(nodeId, cancellationToken), cancellationToken);

    public Task<WpfLiveBindings?> GetLiveBindingsAsync(bool refresh, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.LiveInspectionForAgent.BindingsForAgentAsync(refresh, cancellationToken), cancellationToken);

    /// <summary>
    /// Starts <paramref name="action"/> on the UI thread and waits for what it started. A failure the shell did not put into
    /// words for the model (a pipe that closed, a process that went away) still reaches it as a sentence.
    /// </summary>
    private async Task<T> OnUiAsync<T>(Func<Task<T>> action, CancellationToken token)
    {
        Task<T>? started = null;
        await dispatcher.InvokeAsync(() =>
        {
            try
            {
                started = action();
            }
            catch (Exception ex)
            {
                started = Task.FromException<T>(ex);
            }
        }, token).ConfigureAwait(false);
        try
        {
            return await started!.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or InvalidOperationException))
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        PreviewClient? preview;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _idle?.Cancel();
            _idle?.Dispose();
            _idle = null;
            preview = _preview;
            _preview = null;
        }
        if (preview is not null) await preview.DisposeAsync().ConfigureAwait(false);
    }
}
