using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// A command that windows can be bound to.
/// </summary>
[Support(ApiSupport.Partial, "Windows can only be bound to an AsyncCommand, not to other classes with this interface.")]
public interface IAsyncCommand
{
    bool CanExecute { get; }

    Task ExecuteAsync(object parameter, IClientContext clientContext, CancellationToken cancellationToken);
}
