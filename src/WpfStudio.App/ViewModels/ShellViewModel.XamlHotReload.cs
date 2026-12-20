using System.Collections.Specialized;
using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Inspection;
using WpfStudio.App.Services;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The shell as the host of XAML Hot Reload: it tells live inspection about edits and saves of open XAML documents while a session
/// runs, resolves running elements to the build's files, writes to Output and restarts the application.
/// </summary>
public sealed partial class ShellViewModel : IXamlHotReloadHost
{
    /// <summary>Called once from <see cref="InitializeSettings"/>: the toggle is a setting.</summary>
    private void InitializeXamlHotReload()
    {
        LiveInspection.AttachHotReloadHost(this);
        LiveInspection.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(InspectionViewModel.XamlHotReload)) ScheduleSettingsSave();
        };
    }

    /// <summary>Debug › XAML Hot Reload, for the command palette.</summary>
    [RelayCommand]
    private void ToggleXamlHotReload()
    {
        LiveInspection.XamlHotReload = !LiveInspection.XamlHotReload;
        Status = LiveInspection.XamlHotReload ? "XAML Hot Reload on: saved and paused edits to XAML show in an app launched with inspection" : "XAML Hot Reload off";
    }

    IReadOnlyList<XamlBuildSource> IXamlHotReloadHost.HotReloadSources => InspectionSources.BuildSources;

    Task<XamlBuildSource?> IXamlHotReloadHost.ResolveHotReloadSourceAsync(InspectionSourceHint hint, InspectionModuleCatalog modules, CancellationToken cancellationToken) =>
        InspectionSources.ResolveBuildSourceAsync(hint, modules, cancellationToken);

    IDisposable IXamlHotReloadHost.WatchXamlDocuments(Action<DocumentState, XamlDocumentEvent> changed) => new XamlDocumentWatch(this, changed);

    DocumentState? IXamlHotReloadHost.FindOpenDocument(string path) =>
        Documents.FirstOrDefault(editor => string.Equals(editor.State.Path, path, StringComparison.OrdinalIgnoreCase))?.State;

    void IXamlHotReloadHost.AppendHotReloadOutput(string line) => AppendOutput(line);

    Task IXamlHotReloadHost.RestartWithInspectionAsync(bool debug, int? processId) => GuardAsync(async () =>
    {
        if (debug)
        {
            if (Debugger.IsActive) await Debugger.StopCommand.ExecuteAsync(null);
        }
        else if (processId is { } id) await EndInspectedProcessAsync(id);
        await ExecuteWhenAvailableAsync(debug ? DebugWithInspectionCommand : RunWithInspectionCommand);
    });

    /// <summary>
    /// Ends the application a run with inspection started. Live inspection passes its id only while its session is connected, so the id
    /// cannot have been reused by another program.
    /// </summary>
    private static async Task EndInspectedProcessAsync(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.HasExited) return;
            process.Kill();
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(wait.Token);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception
            or NotSupportedException or OperationCanceledException) { /* Already gone, or not ours to end: the launch below still runs. */ }
    }

    /// <summary>Follows the open XAML documents for one inspection session: their opening, every edit and every save.</summary>
    private sealed class XamlDocumentWatch : IDisposable
    {
        private readonly ShellViewModel _shell;
        private readonly Action<DocumentState, XamlDocumentEvent> _changed;
        private readonly HashSet<DocumentState> _followed = [];
        private bool _disposed;

        public XamlDocumentWatch(ShellViewModel shell, Action<DocumentState, XamlDocumentEvent> changed)
        {
            _shell = shell;
            _changed = changed;
            shell.Documents.CollectionChanged += DocumentsChanged;
            // The shell already receives DocumentSavedMessage; a messenger takes one registration per recipient and message.
            shell.Messenger.Register<XamlDocumentWatch, DocumentSavedMessage>(this, static (watch, message) => watch.Report(message.Document, XamlDocumentEvent.Saved));
            Follow();
        }

        private void DocumentsChanged(object? sender, NotifyCollectionChangedEventArgs args) => Follow();

        /// <summary>Subscribes to documents that opened and lets go of those that closed.</summary>
        private void Follow()
        {
            if (_disposed) return;
            var open = _shell.Documents.Select(editor => editor.State).Where(IsXaml).ToHashSet();
            foreach (var gone in _followed.Where(state => !open.Contains(state)).ToArray())
            {
                gone.ContentChanged -= ContentChanged;
                _followed.Remove(gone);
            }
            foreach (var state in open)
            {
                if (!_followed.Add(state)) continue;
                state.ContentChanged += ContentChanged;
                Report(state, XamlDocumentEvent.Opened);
            }
        }

        private static bool IsXaml(DocumentState state) => state.Extension == ".xaml";

        private void ContentChanged(object? sender, EventArgs args)
        {
            if (sender is DocumentState state) Report(state, XamlDocumentEvent.Edited);
        }

        private void Report(DocumentState state, XamlDocumentEvent change)
        {
            if (_disposed || !IsXaml(state)) return;
            // Edits and saves are raised on the UI thread; anything else is moved there, where live inspection keeps its state.
            if (System.Windows.Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
                _shell._dispatcher.Post(() =>
                {
                    if (!_disposed) _changed(state, change);
                });
            else _changed(state, change);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _shell.Documents.CollectionChanged -= DocumentsChanged;
            _shell.Messenger.UnregisterAll(this);
            foreach (var state in _followed) state.ContentChanged -= ContentChanged;
            _followed.Clear();
        }
    }
}
