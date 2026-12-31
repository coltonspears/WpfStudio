using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// Words the question that is asked before running agent sessions end.
/// </summary>
internal static class EndSessionsQuestion
{
    /// <summary>
    /// Asks about <paramref name="ending"/>. <paramref name="closing"/> is what ends them, such as "the solution".
    /// </summary>
    public static UserQuestion For(IReadOnlyList<AgentSessionViewModel> ending, string closing)
    {
        var agents = string.Join(", ", ending.Select(session => session.Agent.Name).Distinct());
        var canResume = ending.All(session => session.Agent.CanResume);

        return ending.Count == 1 ? ForOne(agents, closing, canResume ? "\n\nYou can resume the conversation later from the Agents pane." : "")
            : ForSeveral(ending.Count, agents, closing, canResume ? "\n\nYou can resume the conversations later from the Agents pane." : "");
    }

    private static UserQuestion ForOne(string agent, string closing, string later) =>
        new("End the agent session?", $"{agent} is still running. Closing {closing} ends it, and an agent in the middle of a change leaves it unfinished.{later}")
        {
            Yes = "End session",
            No = "Keep working",
            IsDestructive = true
        };

    private static UserQuestion ForSeveral(int count, string agents, string closing, string later) =>
        new($"End {count} agent sessions?", $"{count} sessions are still running ({agents}). Closing {closing} ends them, and an agent in the middle of a change leaves it unfinished.{later}")
        {
            Yes = "End sessions",
            No = "Keep working",
            IsDestructive = true
        };
}
