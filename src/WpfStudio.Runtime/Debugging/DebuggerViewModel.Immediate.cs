using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Runtime.Debugging;

/// <summary>The Immediate window: expressions and assignments evaluated in the selected frame, with a history.</summary>
public sealed partial class DebuggerViewModel
{
    private const int ImmediateLimit = 500;
    private readonly ImmediateHistory immediateHistory = new();

    /// <summary>What the Immediate window printed, oldest first; the oldest go past <see cref="ImmediateLimit"/> lines.</summary>
    public ObservableCollection<DebugVariableViewModel> ImmediateResults { get; } = [];

    [ObservableProperty]
    public partial string ImmediateInput { get; set; } = "";

    [RelayCommand]
    private void ImmediatePrevious()
    {
        if (immediateHistory.Previous(ImmediateInput) is { } line) ImmediateInput = line;
    }

    [RelayCommand]
    private void ImmediateNext()
    {
        if (immediateHistory.Next() is { } line) ImmediateInput = line;
    }

    [RelayCommand]
    private void ClearImmediate() => ImmediateResults.Clear();

    /// <summary>
    /// Evaluates the typed line in the selected frame (context <c>repl</c>) and prints the result, which opens like a
    /// watch when it has members. An assignment goes through <c>setExpression</c> when the adapter has it. A line that
    /// can change the program's state reads the locals and watches again.
    /// </summary>
    [RelayCommand]
    private Task EvaluateImmediateAsync() => GuardAsync(async () =>
    {
        var line = ImmediateInput.Trim();
        var command = ImmediateCommand.Parse(line);
        if (command is ImmediateCommand.Nothing) return;
        immediateHistory.Add(line);
        ImmediateInput = "";
        if (!IsStopped || SelectedFrame is not { } frame)
        {
            PrintImmediate(new(line, "Pause the program to evaluate expressions.", null, 0) { IsError = true });
            return;
        }
        var version = stopVersion;
        DebugVariableViewModel result;
        try
        {
            if (command is ImmediateCommand.Assign assign && AdapterCapabilities.SetExpression)
            {
                var value = await Requests.SetExpressionAsync(assign.Target, assign.Value, frame.Id);
                result = Expression(assign.Target, value.Value, value.Type.Length == 0 ? null : value.Type, value.VariablesReference, frame.Id);
            }
            else
            {
                // An adapter without setExpression is asked to evaluate the assignment as written, and says what it makes of it.
                var expression = command is ImmediateCommand.Evaluate evaluate ? evaluate.Expression : line;
                var value = await Requests.EvaluateAsync(expression, frame.Id, "repl");
                result = Expression(expression, value.Value, value.Type.Length == 0 ? null : value.Type, value.VariablesReference, frame.Id);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result = new(line, ex.Message, null, 0) { IsError = true };
        }
        PrintImmediate(result);
        if (!result.IsError && ImmediateCommand.MayChangeState(line) && version == stopVersion && IsStopped && SelectedFrame?.Id == frame.Id) await RefreshValuesAsync(frame);
    });

    private void PrintImmediate(DebugVariableViewModel result)
    {
        ImmediateResults.Add(result);
        while (ImmediateResults.Count > ImmediateLimit) ImmediateResults.RemoveAt(0);
    }
}
