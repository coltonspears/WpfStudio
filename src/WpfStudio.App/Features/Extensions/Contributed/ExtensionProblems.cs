using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// The problems that extensions found, for the Problems pane.
/// </summary>
/// <param name="messenger">Tells the pane about changes.</param>
public sealed class ExtensionProblems(IMessenger messenger)
{
    private readonly Dictionary<string, IReadOnlyList<WorkspaceDiagnostic>> _bySource = [];

    /// <summary>
    /// Every problem.
    /// </summary>
    public IEnumerable<WorkspaceDiagnostic> All => _bySource.Values.SelectMany(problems => problems);

    /// <summary>
    /// Replaces the problems of one source.
    /// </summary>
    /// <param name="source">Who found them.</param>
    /// <param name="problems">The problems.</param>
    public void Set(string source, IReadOnlyList<WorkspaceDiagnostic> problems)
    {
        if (problems.Count == 0 && !_bySource.ContainsKey(source))
        {
            return;
        }

        if (problems.Count == 0)
        {
            _bySource.Remove(source);
        }
        else
        {
            _bySource[source] = problems;
        }

        messenger.Send(new ExtensionProblemsChangedMessage());
    }
}
