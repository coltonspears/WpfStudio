using WpfStudio.Extensibility.Ide.Debugging;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// A debugger with a program that is always paused at the same place.
/// </summary>
internal sealed class MemoryDebugger : IIdeDebugger
{
    private readonly List<IdeBreakpoint> _breakpoints = [];

    /// <inheritdoc/>
    public bool IsActive => Pause is not null;

    /// <inheritdoc/>
    public int? ProcessId { get; set; }

    /// <inheritdoc/>
    public PauseReason? Pause { get; set; }

    /// <summary>
    /// The processes that were attached to.
    /// </summary>
    public List<int> Attached { get; } = [];

    /// <inheritdoc/>
    public IReadOnlyList<IdeBreakpoint> Breakpoints => _breakpoints;

    /// <inheritdoc/>
    public IdeThread? Thread => IsActive ? new IdeThread(7, "Main") : null;

    /// <inheritdoc/>
    public Task<IReadOnlyList<IdeFrame>> ReadStackAsync() => Task.FromResult<IReadOnlyList<IdeFrame>>([new("App.Shop.Sell()", @"C:\App\Shop.cs", 12), new("[External Code]", null, 0)]);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IdeValue>> ReadLocalsAsync(int frame)
    {
        await Task.Yield();

        return frame == 0 ? [new("order", "{App.Order}", "App.Order", 5)] : [];
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<IdeValue>> ReadMembersAsync(int reference) => Task.FromResult<IReadOnlyList<IdeValue>>(reference == 5 ? [new("Total", "12", "int", 0)] : []);

    /// <inheritdoc/>
    public Task<IdeValue?> EvaluateAsync(string expression) => Task.FromResult(expression == "1 + 1" ? new IdeValue(expression, "2", "int", 0) : null);

    /// <inheritdoc/>
    public Task SetAsync(IdeBreakpoint breakpoint)
    {
        _breakpoints.RemoveAll(item => item.Path == breakpoint.Path && item.Line == breakpoint.Line);
        _breakpoints.Add(breakpoint);

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task RemoveAsync(IdeBreakpoint breakpoint)
    {
        _breakpoints.RemoveAll(item => item.Path == breakpoint.Path && item.Line == breakpoint.Line);

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task AttachAsync(int process)
    {
        Attached.Add(process);

        return Task.CompletedTask;
    }
}
