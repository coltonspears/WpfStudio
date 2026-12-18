namespace WpfStudio.Core.Layout;

/// <summary>
/// Which layout the window switches to by itself in each situation; null means it does not switch. Only the debugging rule
/// is on until the person changes it, as Visual Studio keeps a separate layout for debugging.
/// </summary>
public sealed record WindowLayoutRules
{
    public string? WhileDebugging { get; init; } = WindowLayoutNames.Debugging;
    public string? WhileTesting { get; init; }
    public string? WhenXamlActive { get; init; }

    /// <summary>The rules with every one that names a layout outside <paramref name="layouts"/> turned off, each name spelled as the layout is.</summary>
    public WindowLayoutRules Within(IReadOnlyCollection<string> layouts)
    {
        string? Known(string? name) => name is null ? null : layouts.FirstOrDefault(layout => WindowLayoutNames.Same(layout, name));
        return new() { WhileDebugging = Known(WhileDebugging), WhileTesting = Known(WhileTesting), WhenXamlActive = Known(WhenXamlActive) };
    }

    /// <summary>The rules after a layout was renamed: a rule that named it names it by its new name.</summary>
    public WindowLayoutRules Renamed(string from, string to)
    {
        string? Rename(string? name) => WindowLayoutNames.Same(name, from) ? to : name;
        return new() { WhileDebugging = Rename(WhileDebugging), WhileTesting = Rename(WhileTesting), WhenXamlActive = Rename(WhenXamlActive) };
    }
}

/// <summary>What the window is doing, as far as the layout rules care.</summary>
public readonly record struct WindowLayoutSituation(bool IsDebugging, bool IsTesting, bool IsXamlActive);

public static class WindowLayoutDecision
{
    /// <summary>
    /// The layout the window should show now, or null for the arrangement the person had before any rule applied. Debugging
    /// comes first, then running tests, then a XAML file being active; a situation whose rule is off, or names a layout that
    /// no longer exists, leaves the choice to the next one. Debugging a test therefore uses the debugging rule.
    /// </summary>
    public static string? Choose(WindowLayoutRules rules, WindowLayoutSituation situation, IReadOnlyCollection<string> layouts)
    {
        string? Existing(string? name) => name is null ? null : layouts.FirstOrDefault(layout => WindowLayoutNames.Same(layout, name));
        return (situation.IsDebugging ? Existing(rules.WhileDebugging) : null)
            ?? (situation.IsTesting ? Existing(rules.WhileTesting) : null)
            ?? (situation.IsXamlActive ? Existing(rules.WhenXamlActive) : null);
    }
}
