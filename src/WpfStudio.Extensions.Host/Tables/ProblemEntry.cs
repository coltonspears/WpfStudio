using System.Diagnostics.CodeAnalysis;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.TableControl;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Problems;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// A row of the Problems pane.
/// </summary>
/// <param name="problems">The pane.</param>
/// <param name="problem">The row.</param>
internal sealed class ProblemEntry(IIdeProblems problems, IdeProblem problem) : ITableEntryHandle
{
    /// <inheritdoc/>
    public object Identity => problem;

    /// <inheritdoc/>
    public bool AreDetailsShown { get; set; }

    /// <inheritdoc/>
    public bool CanShowDetails => false;

    /// <inheritdoc/>
    public bool HasVerticalContent => false;

    /// <inheritdoc/>
    public bool IsSelected { get; set; }

    /// <inheritdoc/>
    public bool IsVisible => true;

    /// <inheritdoc/>
    public bool TryGetValue(string keyName, [NotNullWhen(true)] out object? content)
    {
        content = keyName.ToUpperInvariant() switch
        {
            "TEXT" or "FULLTEXT" => problem.Text,
            "ERRORSEVERITY"      => SeverityOf(problem.Severity),
            "ERRORCODE"          => problem.Code,
            "DOCUMENTNAME"       => problem.File,
            "LINE"               => problem.Line - 1,
            "COLUMN"             => problem.Column - 1,
            "PROJECTNAME"        => problem.Project,
            "HELPLINK"           => problem.HelpLink,
            _                    => null
        };

        return content is not null;
    }

    /// <inheritdoc/>
    public bool CanSetValue(string keyName) => false;

    /// <inheritdoc/>
    public bool TrySetValue(string keyName, object content) => false;

    /// <inheritdoc/>
    public void EnsureVisible() => problems.Show();

    /// <inheritdoc/>
    public bool NavigateTo(bool isPreview)
    {
        _ = problems.GoToAsync(problem);

        return problem.File is not null;
    }

    /// <inheritdoc/>
    public bool NavigateToHelp() => false;

    /// <inheritdoc/>
    public ITableEntriesSnapshot? PinSnapshot() => null;

    /// <inheritdoc/>
    public void UnpinSnapshot()
    {
    }

    /// <inheritdoc/>
    public bool TryGetEntry([NotNullWhen(true)] out ITableEntry? tableEntry)
    {
        tableEntry = this;

        return true;
    }

    /// <inheritdoc/>
    public bool TryGetFactory([NotNullWhen(true)] out ITableEntriesSnapshotFactory? factory, out int versionNumber, out int index)
    {
        factory = null;
        versionNumber = 0;
        index = 0;

        return false;
    }

    /// <inheritdoc/>
    public bool TryGetSnapshot([NotNullWhen(true)] out ITableEntriesSnapshot? snapshot, out int index)
    {
        snapshot = null;
        index = 0;

        return false;
    }

    private static __VSERRORCATEGORY SeverityOf(ProblemSeverity severity) => severity switch
    {
        ProblemSeverity.Error   => __VSERRORCATEGORY.EC_ERROR,
        ProblemSeverity.Warning => __VSERRORCATEGORY.EC_WARNING,
        _                       => __VSERRORCATEGORY.EC_MESSAGE
    };
}
