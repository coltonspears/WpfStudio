namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// An object that tells when it is no longer used.
/// </summary>
public interface ISupportDisposalNotification : System.ComponentModel.INotifyPropertyChanged
{
    bool IsDisposed { get; }
}
