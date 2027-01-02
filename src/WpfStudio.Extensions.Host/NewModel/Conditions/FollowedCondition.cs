namespace WpfStudio.Extensions.Host.NewModel.Conditions;

/// <summary>
/// A condition whose changes someone wants to hear of.
/// </summary>
internal sealed class FollowedCondition
{
    private readonly Func<bool> _isMet;
    private readonly Action<bool> _change;
    private bool _wasMet;

    /// <summary>
    /// Takes the state at the start.
    /// </summary>
    /// <param name="isMet">Says whether it is met.</param>
    /// <param name="change">Hears of changes.</param>
    public FollowedCondition(Func<bool> isMet, Action<bool> change)
    {
        _isMet = isMet;
        _change = change;
        _wasMet = isMet();
    }

    /// <summary>
    /// Looks whether it has changed.
    /// </summary>
    public void Look()
    {
        var isMet = _isMet();
        if (isMet != _wasMet)
        {
            _wasMet = isMet;
            _change(isMet);
        }
    }
}
