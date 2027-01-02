using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// A command that windows can be bound to. It runs outside of the thread of the windows.
/// </summary>
public class AsyncCommand : NotifyPropertyChangedObject, IAsyncCommand, System.Windows.Input.ICommand
{
    private readonly Func<object, IClientContext, CancellationToken, Task> _execute;
    private EventHandler _canExecuteChanged;

    public AsyncCommand(Func<object, IClientContext, CancellationToken, Task> executeCallback)
    {
        _execute = executeCallback;
    }

    public AsyncCommand(Func<object, CancellationToken, Task> executeCallback)
        : this((parameter, _, cancellationToken) => executeCallback(parameter, cancellationToken))
    {
    }

    /// <inheritdoc/>
    event EventHandler System.Windows.Input.ICommand.CanExecuteChanged
    {
        add => _canExecuteChanged += value;
        remove => _canExecuteChanged -= value;
    }

    public bool CanExecute
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                UiThread.Run(() => _canExecuteChanged?.Invoke(this, EventArgs.Empty));
            }
        }
    }
    = true;

    [Support(ApiSupport.Partial, "The name of its type is WpfStudio's own.")]
    public RunningCount RunningCommandsCount { get; } = new();

    /// <summary>
    /// Runs a command for a window. The host sets it.
    /// </summary>
    internal static Action<AsyncCommand, object> Start { get; set; }

    public async Task ExecuteAsync(object parameter, IClientContext clientContext, CancellationToken cancellationToken)
    {
        RunningCommandsCount.Change(1);
        try
        {
            await _execute(parameter, clientContext, cancellationToken);
        }
        finally
        {
            RunningCommandsCount.Change(-1);
        }
    }

    /// <inheritdoc/>
    bool System.Windows.Input.ICommand.CanExecute(object parameter) => CanExecute;

    /// <inheritdoc/>
    void System.Windows.Input.ICommand.Execute(object parameter) => Start?.Invoke(this, parameter);
}
