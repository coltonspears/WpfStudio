using System.IO;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.Core.Wpf.Usage;

namespace WpfStudio.App.Features.Showcase;

/// <summary>What a showcase can show: the view it was opened on, or a control of the same project in a line of markup.</summary>
/// <param name="Sample">The markup a control starts with; null for the view itself.</param>
/// <param name="Namespace">The control's CLR namespace.</param>
public sealed record ShowcaseSubject(string Name, string Detail, string? Sample = null, string Namespace = "")
{
    public bool IsControl => Sample is not null;
    /// <summary>The control's full name; null for the view.</summary>
    public string? ControlType => !IsControl ? null : Namespace.Length == 0 ? Name : Namespace + "." + Name;
}

/// <summary>A usage video was made, by a showcase or for an agent. A showcase that shows the same files reads them again.</summary>
public sealed record UsagePublishedMessage(object Sender, string Folder, string Name);

/// <summary>What a showcase needs from the shell.</summary>
public interface IShowcaseHost
{
    /// <summary>The view as the editor has it now, with its project's last build.</summary>
    /// <exception cref="IOException">The view cannot be read.</exception>
    ViewSnapshotSource ShowcaseSource(string viewPath);
    /// <summary>The controls the view's project declares, the view's own class left out.</summary>
    IReadOnlyList<ShowcaseSubject> ShowcaseControls(string viewPath);
    /// <summary>The folder whose docs/controls keeps what is made: the solution's, or the project's without one.</summary>
    string DocumentationRoot(string viewPath);
    /// <summary>The folder of the view's project; the view's own folder when no project has it.</summary>
    string ProjectDirectory(string viewPath);
    /// <summary>Changes to a script that no video was made of yet, by the folder of its files; null when there are none. They are personal, so they are kept in the profile.</summary>
    Task<UsageScript?> ReadUsageDraftAsync(string folder, CancellationToken cancellationToken);
    /// <summary>Keeps such changes, or forgets them when <paramref name="draft"/> is null.</summary>
    Task KeepUsageDraftAsync(string folder, UsageScript? draft);
    /// <summary>Asks the coding agent to show and explain the control. Its request is typed for the user to send.</summary>
    Task AskAgentForUsageAsync(string viewPath, string? controlType);
    Task AskAgentForSampleDataAsync(string viewPath);
    Task<string?> PickPictureFileAsync(string suggestedName);
    /// <summary>False when another program holds the clipboard.</summary>
    bool CopyPicture(byte[] png);
    void OpenFile(string path);
    void Reveal(string path);
    CancellationToken Lifetime { get; }
}
