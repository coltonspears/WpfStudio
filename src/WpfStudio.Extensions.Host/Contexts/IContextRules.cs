using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// Turns on the UI contexts that extensions describe by rules.
/// </summary>
internal interface IContextRules
{
    /// <summary>
    /// Begins to follow rules.
    /// </summary>
    /// <param name="rules">The rules.</param>
    void Add(IEnumerable<UiContextRule> rules);
}
