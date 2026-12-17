using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.App.Features.Inspection;

/// <summary>What happened to an open XAML document, as XAML Hot Reload follows it.</summary>
public enum XamlDocumentEvent { Opened, Edited, Saved }

/// <summary>
/// What XAML Hot Reload needs from the shell: the files the running application was built from, the open documents' edits and
/// saves, the Output pane and a way to start the application again. Live inspection follows documents only while a session runs.
/// </summary>
public interface IXamlHotReloadHost
{
    /// <summary>The XAML files of the build that was launched with inspection, captured at launch; empty when source verification was off.</summary>
    IReadOnlyList<XamlBuildSource> HotReloadSources { get; }

    /// <summary>The captured build file a running element's source hint was compiled from, or null when that cannot be proven.</summary>
    Task<XamlBuildSource?> ResolveHotReloadSourceAsync(InspectionSourceHint hint, InspectionModuleCatalog modules, CancellationToken cancellationToken);

    /// <summary>
    /// Follows the open documents until disposed: every open document is reported as <see cref="XamlDocumentEvent.Opened"/> first, then
    /// each opened, edited or saved one as it happens. Callbacks arrive on the UI thread.
    /// </summary>
    IDisposable WatchXamlDocuments(Action<DocumentState, XamlDocumentEvent> changed);

    /// <summary>The open document for a path, or null when it is not open.</summary>
    DocumentState? FindOpenDocument(string path);

    void AppendHotReloadOutput(string line);

    /// <summary>
    /// Closes the running application (stops the debugger for a debug session; ends the process for a run, when <paramref name="processId"/>
    /// is given) and launches it again with inspection, so changes that need a restart show.
    /// </summary>
    Task RestartWithInspectionAsync(bool debug, int? processId);
}
