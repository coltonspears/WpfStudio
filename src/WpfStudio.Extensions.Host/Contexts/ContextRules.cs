using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// Looks at the rules again each time something happens in the window that they may be about.
/// </summary>
internal sealed class ContextRules : ObservableRecipient, IContextRules, IRecipient<IdeStateChangedMessage>, IRecipient<DocumentChangedMessage>, IRecipient<SolutionChangedMessage>
{
    private readonly IRuleTerms _terms;
    private readonly List<FollowedRule> _rules = [];

    /// <summary>
    /// Creates the object without rules.
    /// </summary>
    /// <param name="terms">Says which terms hold.</param>
    /// <param name="messenger">Tells what happens in the window.</param>
    public ContextRules(IRuleTerms terms, IMessenger messenger)
        : base(messenger)
    {
        _terms = terms;
        IsActive = true;
    }

    /// <inheritdoc/>
    public void Add(IEnumerable<UiContextRule> rules)
    {
        foreach (var rule in rules)
        {
            var followed = new FollowedRule(rule, _terms);
            _rules.Add(followed);
            foreach (var context in rule.Terms.Values.Where(term => Guid.TryParse(term, out _)).Select(Guid.Parse))
            {
                UIContext.FromUIContextGuid(context).UIContextChanged += (_, _) => followed.Look();
            }

            followed.Look();
        }
    }

    /// <inheritdoc/>
    public void Receive(IdeStateChangedMessage message) => Look();

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        if (message.Change is DocumentChange.Activated or DocumentChange.Closed)
        {
            Look();
        }
    }

    /// <inheritdoc/>
    public void Receive(SolutionChangedMessage message) => Look();

    private void Look()
    {
        foreach (var rule in _rules)
        {
            rule.Look();
        }
    }
}
