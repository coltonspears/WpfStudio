using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Contexts;

namespace WpfStudio.Extensions.Host.NewModel.Conditions;

/// <summary>
/// Knows when the conditions of extensions are met.
/// </summary>
internal sealed class ModelConditions : ObservableRecipient, IRecipient<IdeStateChangedMessage>, IRecipient<DocumentChangedMessage>, IRecipient<SolutionChangedMessage>
{
    private readonly IRuleTerms _terms;
    private readonly List<FollowedCondition> _followed = [];

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="terms">Knows the parts of conditions.</param>
    /// <param name="messenger">Tells of changes.</param>
    public ModelConditions(IRuleTerms terms, IMessenger messenger)
        : base(messenger)
    {
        _terms = terms;
        IsActive = true;
    }

    /// <summary>
    /// Whether a condition is met now. None is always met.
    /// </summary>
    /// <param name="condition">The condition.</param>
    public bool IsMet(ActivationConstraint? condition) => condition?.IsMet(_terms.Holds) ?? true;

    /// <summary>
    /// Whether something with a condition belongs to the window from the start. Visual Studio always begins without a solution, so
    /// waiting for none to be open means to start with the window.
    /// </summary>
    /// <param name="condition">The condition.</param>
    public bool IsMetAtStart(ActivationConstraint? condition) =>
        IsMet(condition) || condition?.IsMet(term => IsNoSolution(term) || _terms.Holds(term)) == true;

    /// <summary>
    /// Tells each time a condition begins or ceases to be met.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <param name="change">Hears whether it is met. It isn't called for the state at the start.</param>
    public void Follow(ActivationConstraint condition, Action<bool> change)
    {
        var followed = new FollowedCondition(() => IsMet(condition), change);
        _followed.Add(followed);
        foreach (var context in condition.Terms.Where(term => Guid.TryParse(term, out _)).Select(Guid.Parse))
        {
            UIContext.FromUIContextGuid(context).UIContextChanged += (_, _) => followed.Look();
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

    private static bool IsNoSolution(string term) => Guid.TryParse(term, out var context) && context == VSConstants.UICONTEXT.NoSolution_guid;

    private void Look()
    {
        foreach (var condition in _followed.ToList())
        {
            condition.Look();
        }
    }
}
