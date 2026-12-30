using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Agents.History;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

internal sealed class ShellTestContext : IAsyncDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio-ShellTests-" + Guid.NewGuid().ToString("N"));
    public FakeDialogs Dialogs { get; } = new();
    public InlineDispatcher Dispatcher { get; } = new();
    public DocumentStore Store { get; }
    public WorkspaceClient Workspace { get; }
    public XamlCompletionService Xaml { get; }
    public ShellViewModel Shell { get; }
    private readonly ServiceProvider _services;
    /// <summary>The container the shell came from, for a test that needs a service the shell does not expose.</summary>
    internal IServiceProvider Services => _services;
    internal FakeDesktop Desktop { get; } = new();
    internal FakeTheme Theme { get; } = new();
    public ShellTestContext(WpfStudio.Runtime.Design.IPreviewClient? previewClient = null, Action<IServiceCollection>? configure = null)
    {
        Directory.CreateDirectory(Root);
        var services = new ServiceCollection().AddWpfStudio(Dispatcher);
        services.Configure<StudioPaths>(paths => paths.DataDirectory = Path.Combine(Root, "state"));
        services.AddSingleton<IFileDialogService>(Dialogs); services.AddSingleton<IUserDialogService>(Dialogs);
        services.AddSingleton<IDesktopService>(Desktop); services.AddSingleton<IClipboardService>(Desktop); services.AddSingleton<IThemeService>(Theme);
        // Every workspace load checks the machine's .NET; RuntimeCheckViewModelTests cover that, and here it would only add three dotnet processes per load.
        services.AddSingleton<WpfStudio.Workspace.Runtimes.IDotNetInventorySource>(new NothingInstalled());
        // The conversations of the person who runs the tests are nobody's test data. A test puts its own below this folder.
        services.AddSingleton<IAgentHistory>(new AgentHistory(AgentHistoryFolders.Below(Path.Combine(Root, "home"))));
        if (previewClient != null) services.AddSingleton(previewClient);
        configure?.Invoke(services);
        _services = services.BuildServiceProvider();
        Shell = _services.GetRequiredService<ShellViewModel>();
        // A test that adds a file to a loaded project decides for itself when the projects are loaded again. Left on, the
        // refresh would start an MSBuild load in the background of every such test and swap the workspace under it.
        Shell.Editor.AutoRefreshProject = false;
        Store = _services.GetRequiredService<DocumentStore>();
        Workspace = _services.GetRequiredService<WorkspaceClient>();
        Xaml = _services.GetRequiredService<XamlCompletionService>();
    }
    /// <summary>
    /// Runs a test on its own dispatcher thread with the app's dispatcher, so work posted from a file watcher or timer waits its turn there.
    /// <see cref="InlineDispatcher"/> runs that work on the posting thread instead, where it can rewrite a collection while the test reads it.
    /// </summary>
    public static Task OnUiThreadAsync(Func<ShellTestContext, Task> test, Action<IServiceCollection>? configure = null)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await using (var context = new ShellTestContext(configure: services => { services.AddSingleton<IUiDispatcher>(new UiDispatcher(dispatcher)); configure?.Invoke(services); }))
                        await test(context);
                    completion.SetResult();
                }
                catch (Exception exception) { completion.SetException(exception); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }
    public async Task<string> CreateFileAsync(string name, string content)
    {
        string path = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, content);
        return path;
    }
    public async ValueTask DisposeAsync()
    {
        if (Shell.IsPreviewOpen) Shell.ChangeReview.CancelCommand.Execute(null);
        await _services.DisposeAsync();
        await DeleteRootAsync();
    }
    private async Task DeleteRootAsync()
    {
        string root = Path.GetFullPath(Root);
        string temporaryDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        if (!string.Equals(Path.GetDirectoryName(root), temporaryDirectory, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(root).StartsWith("WpfStudio-ShellTests-", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to clean a path outside this test's temporary directory.");
        // Git writes its objects read-only, and a folder with such a file in it cannot be deleted.
        var git = Path.Combine(root, ".git");
        if (Directory.Exists(git))
        {
            foreach (var file in Directory.EnumerateFiles(git, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        }
        // A disposed shell has waited for the processes that run in a project's
        // folder: the language worker and the launch-choice listing. Allow other
        // transient Windows handles, such as a scanner's, to close; persistent I/O
        // errors still fail cleanup after seven attempts (3.15 seconds of delay).
        for (int attempt = 0; ; attempt++)
        {
            try { Directory.Delete(root, recursive: true); return; }
            catch (IOException) when (attempt < 6)
            { await Task.Delay(50 << attempt).ConfigureAwait(false); }
            catch (IOException exception) { throw new IOException(exception.Message + FolderHolders.Describe(root), exception); }
        }
    }
}

internal sealed class InlineDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); action(); return Task.CompletedTask; }
}

/// <summary>A machine that reports nothing, which the runtime check reads as "cannot tell" and so lists nothing.</summary>
internal sealed class NothingInstalled : WpfStudio.Workspace.Runtimes.IDotNetInventorySource
{
    public Task<WpfStudio.Workspace.Runtimes.DotNetInventory> ReadAsync(string directory, CancellationToken cancellationToken) => Task.FromResult(new WpfStudio.Workspace.Runtimes.DotNetInventory([], []));
    public Task<WpfStudio.Workspace.Runtimes.SdkRequirement?> FindMissingSdkAsync(string directory, CancellationToken cancellationToken) => Task.FromResult<WpfStudio.Workspace.Runtimes.SdkRequirement?>(null);
    public bool DirectoryExists(string path) => true;
}

internal sealed class FakeDialogs : IFileDialogService, IUserDialogService
{
    public Queue<SaveDecision> SaveDecisions { get; } = new();
    public Queue<bool> Confirmations { get; } = new();
    public Queue<string?> Prompts { get; } = new();
    public Queue<string?> SavePaths { get; } = new();
    /// <summary>The files the open dialog answers, one per question. With nothing queued it was cancelled.</summary>
    public Queue<string?> OpenPaths { get; } = new();
    /// <summary>What the folder picker answers, one per question. With nothing queued the picker was cancelled.</summary>
    public Queue<string?> Folders { get; } = new();
    /// <summary>The folder each folder picker was asked to open in.</summary>
    public List<string?> FolderStarts { get; } = [];
    public List<string> Errors { get; } = [];
    public List<string> SaveQuestions { get; } = [];
    /// <summary>Runs while the named confirmation is open, as dispatcher work does behind a modal message box.</summary>
    public Func<string, Task>? WhileConfirming { get; set; }
    /// <summary>Every confirmation asked, as its title and message.</summary>
    public List<(string Title, string Message)> Confirmed { get; } = [];
    public async Task<bool> ConfirmAsync(string title, string message)
    {
        Confirmed.Add((title, message));
        if (WhileConfirming is { } work) await work(title);
        return Confirmations.TryDequeue(out bool answer) && answer;
    }
    /// <summary>Runs while the save question is open, as dispatcher work does behind a modal message box.</summary>
    public Func<Task>? WhileAsking { get; set; }
    public async Task<SaveDecision> AskSaveAsync(string documentName)
    {
        SaveQuestions.Add(documentName);
        if (WhileAsking is { } work) await work();
        return SaveDecisions.TryDequeue(out SaveDecision answer) ? answer : SaveDecision.Cancel;
    }
    public Task<string?> PromptAsync(string title, string message, string defaultValue = "") => Task.FromResult(Prompts.TryDequeue(out string? value) ? value : defaultValue);
    public Task ShowErrorAsync(string title, string message) { Errors.Add(title + ": " + message); return Task.CompletedTask; }
    public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null) => Task.FromResult(OpenPaths.TryDequeue(out string? path) ? path : null);
    public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null) => Task.FromResult(SavePaths.TryDequeue(out string? path) ? path : null);
    public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null)
    {
        FolderStarts.Add(initialDirectory);
        return Task.FromResult(Folders.TryDequeue(out string? path) ? path : null);
    }
}
