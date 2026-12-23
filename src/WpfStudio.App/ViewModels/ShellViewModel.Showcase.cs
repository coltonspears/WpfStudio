using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.QuickLook;
using WpfStudio.App.Features.Showcase;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Core.IO;
using WpfStudio.Core.Wpf.Usage;
using WpfStudio.Runtime.Design;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>Showcases: a view or control in a window of its own, one window for each view.</summary>
public sealed partial class ShellViewModel : IShowcaseHost, IDesignerShowcaseHost
{
    private readonly Dictionary<string, ShowcaseViewModel> _showcases = new(StringComparer.OrdinalIgnoreCase);
    private Task _closingShowcases = Task.CompletedTask;
    private WorkspaceStateStore<UsageScript>? _usageDrafts;
    private WorkspaceStateStore<UsageScript> UsageDrafts => _usageDrafts ??= new("showcase-drafts", _paths.DataDirectory);

    /// <summary>A showcase was opened, or asked for again: show its window.</summary>
    public event Action<ShowcaseViewModel>? ShowcaseRequested;

    /// <summary>Makes the preview process of a showcase; tests replace it.</summary>
    internal Func<IPreviewClient> ShowcaseClients { get; set; } = () => new PreviewClient();
    internal INarrator Narrator { get; set; } = new SpeechNarrator();

    /// <summary>WPF › Open view in its own window</summary>
    [RelayCommand]
    private Task OpenShowcaseAsync() => GuardAsync(() =>
    {
        string? path = ActiveDocument?.State.Path is { } active && active.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ? active : Designer.SourcePath;
        if (path is not null) return ShowcaseAsync(path);
        Status = "Open a XAML view to show it in a window of its own";
        return Task.CompletedTask;
    });

    Task IDesignerShowcaseHost.OpenShowcaseAsync(string viewPath) => GuardAsync(() => ShowcaseAsync(viewPath));

    private async Task ShowcaseAsync(string viewPath)
    {
        if (_showcases.TryGetValue(viewPath, out var open))
        {
            ShowcaseRequested?.Invoke(open);
            return;
        }
        var showcase = new ShowcaseViewModel(this, viewPath, ShowcaseClients(), Narrator, _dispatcher, Messenger);
        _showcases.Add(viewPath, showcase);
        // The window comes first and shows that the view is being drawn.
        ShowcaseRequested?.Invoke(showcase);
        await showcase.OpenAsync();
    }

    /// <summary>The window of a showcase was closed.</summary>
    internal void CloseShowcase(ShowcaseViewModel showcase)
    {
        _showcases.Remove(showcase.ViewPath);
        _closingShowcases = CloseAfterAsync(_closingShowcases);

        async Task CloseAfterAsync(Task former)
        {
            try { await showcase.DisposeAsync(); }
            catch (Exception exception) { ReportBackgroundFault(exception); }
            await former;
        }
    }

    /// <summary>Closing a showcase keeps what was written in it, which has to be done before the program ends.</summary>
    private Task CloseShowcasesAsync()
    {
        foreach (var showcase in _showcases.Values.ToArray()) CloseShowcase(showcase);
        return _closingShowcases;
    }

    async Task<UsageScript?> IShowcaseHost.ReadUsageDraftAsync(string folder, CancellationToken cancellationToken) => (await UsageDrafts.LoadAsync(folder, cancellationToken)).FirstOrDefault();
    Task IShowcaseHost.KeepUsageDraftAsync(string folder, UsageScript? draft) => UsageDrafts.SaveAsync(folder, draft is null ? [] : [draft]);

    ViewSnapshotSource IShowcaseHost.ShowcaseSource(string viewPath)
    {
        // As the designer shows it, when it shows this view: its size, scenario and mode.
        if (Designer.SourcePath is { Length: > 0 } shown && IsPath(shown, viewPath) && Designer.CaptureViewSnapshot(out _) is { } designed) return designed;
        var source = ((IAgentWpfShell)this).PreviewSourceForAgent(viewPath);
        string directory = Path.GetDirectoryName(source.Project?.ProjectPath ?? viewPath) ?? "";
        string? assembly = source.Project is { } project ? ProjectDiscovery.FindBuiltAssembly(project, source.Configuration) : null;
        if (assembly is not null && Directory.Exists(assembly)) assembly = Path.Combine(assembly, (source.Project!.AssemblyName ?? source.Project.Name) + ".dll");
        return new(viewPath, source.EditorText ?? SharedFile.ReadAllText(viewPath), new(directory, assembly, source.Project?.ProjectAssetsPath, source.ResolveReferences),
            new(SnapshotSettings.DefaultScenario, ShowcaseViewModel.ViewSize.Width, ShowcaseViewModel.ViewSize.Height, SizeToRoot: true), null, Symbols.Paths);
    }

    IReadOnlyList<ShowcaseSubject> IShowcaseHost.ShowcaseControls(string viewPath)
    {
        var project = OpenEditor(viewPath)?.XamlProject ?? Projects.FirstOrDefault(candidate => candidate.Files.Any(file => IsPath(file.Path, viewPath)));
        return [.. ProjectControlsOf(viewPath, project).Where(control => control.TypeName is not null)
            .Select(control => new ShowcaseSubject(control.TypeName!, control.Description, UsageMarkup.For(control.TypeName!), control.ClrNamespace ?? ""))];
    }

    string IShowcaseHost.DocumentationRoot(string viewPath) => DocumentationRootOf(viewPath);

    string IShowcaseHost.ProjectDirectory(string viewPath) => ProjectDirectoryOf(viewPath);

    private string DocumentationRootOf(string viewPath) => ((IViewSnapshotHost)this).SolutionDirectory ?? ProjectDirectoryOf(viewPath);

    private string ProjectDirectoryOf(string viewPath) =>
        Path.GetDirectoryName(Projects.FirstOrDefault(project => project.Files.Any(file => IsPath(file.Path, viewPath)))?.ProjectPath ?? viewPath) ?? "";

    Task IShowcaseHost.AskAgentForUsageAsync(string viewPath, string? controlType) => GuardAsync(() =>
    {
        var folder = Workspace is null ? null : WorkspaceRoot;
        return CodingAgents.HandOverAsync(agent => AgentPrompts.Usage(AgentPrompts.FileReference(agent.Files, folder, viewPath), controlType));
    });

    Task IShowcaseHost.AskAgentForSampleDataAsync(string viewPath) => ((IDesignerAgentHost)this).AskAgentForSampleDataAsync(viewPath);
    Task<string?> IShowcaseHost.PickPictureFileAsync(string suggestedName) => _files.SaveFileAsync("Save picture", "PNG picture (*.png)|*.png", suggestedName);

    bool IShowcaseHost.CopyPicture(byte[] png)
    {
        using var stream = new MemoryStream(png);
        return QuickLookDesktop.Shared.TrySetImage(BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
    }

    void IShowcaseHost.OpenFile(string path) => GuardAsync(() => NavigateAsync(path, 1, 1)).Forget(ReportBackgroundFault);
    void IShowcaseHost.Reveal(string path) => _desktop.Reveal(path);
    CancellationToken IShowcaseHost.Lifetime => _lifetime.Token;
}
