using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.TableControl;
using Microsoft.VisualStudio.Shell.TableManager;

namespace WpfStudio.Extensions.Tests.Tables;

/// <summary>
/// Rows about misspelled words, one on each line.
/// </summary>
/// <param name="version">The number of this state.</param>
/// <param name="words">The words.</param>
internal sealed class SpellingRows(int version, IReadOnlyList<string> words) : WpfTableEntriesSnapshotBase
{
    /// <inheritdoc/>
    public override int Count => words.Count;

    /// <inheritdoc/>
    public override int VersionNumber => version;

    /// <inheritdoc/>
    public override bool TryGetValue(int index, string keyName, out object? content)
    {
        content = keyName switch
        {
            StandardTableKeyNames.Text          => $"Misspelled: {words[index]}",
            StandardTableKeyNames.ErrorCode     => "SP1",
            StandardTableKeyNames.ErrorSeverity => __VSERRORCATEGORY.EC_MESSAGE,
            StandardTableKeyNames.DocumentName  => @"C:\Notes.txt",
            StandardTableKeyNames.Line          => index,
            StandardTableKeyNames.Column        => 4,
            StandardTableKeyNames.HelpLink      => "https://example.com/sp1",
            _                                   => null
        };

        return content is not null;
    }
}
