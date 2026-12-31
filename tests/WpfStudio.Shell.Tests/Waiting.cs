global using static WpfStudio.Shell.Tests.Waiting;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace WpfStudio.Shell.Tests;

/// <summary>For what a view model does in its own time.</summary>
internal static class Waiting
{
    /// <summary>
    /// Waits until <paramref name="condition"/> holds. The minute it waits at most is only against a hang: a busy machine has taken
    /// longer than twenty seconds for what usually is done at once. The condition is checked on the caller's own context.
    /// </summary>
    /// <param name="what">What is waited for, in words, where the condition does not say it.</param>
    /// <param name="patience">For work that can take longer than a minute, such as a restore or a first build.</param>
    public static async Task UntilAsync(Func<bool> condition, string? what = null, TimeSpan? patience = null, [CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        var limit = patience ?? TimeSpan.FromMinutes(1);
        var started = Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (Stopwatch.GetElapsedTime(started) > limit) Assert.Fail($"Waited {limit.TotalSeconds:0} s in vain for: {what ?? expression}");
            await Task.Delay(15);
        }
    }

    /// <summary>The same for a condition that has to be asked for.</summary>
    public static async Task UntilAsync(Func<Task<bool>> condition, [CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        var limit = TimeSpan.FromMinutes(1);
        var started = Stopwatch.GetTimestamp();
        while (!await condition())
        {
            if (Stopwatch.GetElapsedTime(started) > limit) Assert.Fail($"Waited {limit.TotalSeconds:0} s in vain for: {expression}");
            await Task.Delay(15);
        }
    }
}
