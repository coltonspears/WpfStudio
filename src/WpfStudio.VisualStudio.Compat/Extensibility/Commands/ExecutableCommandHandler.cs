using System.ComponentModel;
using Microsoft.VisualStudio.Extensibility.Hosting;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// A command that does something.
/// </summary>
public abstract class ExecutableCommandHandler : PlaceholderCommand
{
    protected ExecutableCommandHandler(VisualStudioExtensibility extensibility, string id)
        : base(id)
    {
        Extensibility = extensibility ?? Creation.Current?.Extensibility;
    }

    public bool IsEnabled => EnabledState ?? true;

    /// <summary>
    /// Whether the extension turns it on or off. Null leaves it to the configuration.
    /// </summary>
    internal bool? EnabledState { get; private set; }

    internal bool IsOffWhileRunning => DisableDuringExecution;

    protected VisualStudioExtensibility Extensibility { get; }

    protected bool DisableDuringExecution { get; set; }

    public abstract Task ExecuteCommandAsync(IClientContext context, CancellationToken cancellationToken);

    [Support(ApiSupport.Unsupported, "Commands are only started with a context.")]
    public Task ExecuteCommandAsync(IReadOnlyDictionary<string, object> contextProperties, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void SetEnabledState(bool? state)
    {
        EnabledState = state;
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsEnabled)));
    }
}
