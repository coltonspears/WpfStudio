using System.Windows.Threading;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// A rule and the UI context that it turns on and off.
/// </summary>
internal sealed class FollowedRule
{
    private readonly UiContextRule _rule;
    private readonly IRuleTerms _terms;
    private readonly DispatcherTimer _delay;
    private bool _isWanted;

    /// <summary>
    /// Begins to follow a rule.
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <param name="terms">Says which terms hold.</param>
    public FollowedRule(UiContextRule rule, IRuleTerms terms)
    {
        _rule = rule;
        _terms = terms;
        _delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(rule.DelayMilliseconds) };
        _delay.Tick += (_, _) => Apply();
    }

    // The expression * stands for any of the terms.
    private bool IsMet => _rule.Expression.Trim() == "*"
        ? _rule.Terms.Values.Any(_terms.Holds)
        : BooleanExpression.Holds(_rule.Expression, name => _rule.Terms.TryGetValue(name, out var term) && _terms.Holds(term));

    /// <summary>
    /// Sees whether the rule holds, and turns the context on or off once the rule's delay is over.
    /// </summary>
    public void Look()
    {
        _isWanted = IsMet;
        if (_rule.DelayMilliseconds <= 0)
        {
            Apply();
        }
        else if (!_delay.IsEnabled)
        {
            _delay.Start();
        }
    }

    private void Apply()
    {
        _delay.Stop();
        UIContext.FromUIContextGuid(_rule.Id).IsActive = _isWanted;
    }
}
