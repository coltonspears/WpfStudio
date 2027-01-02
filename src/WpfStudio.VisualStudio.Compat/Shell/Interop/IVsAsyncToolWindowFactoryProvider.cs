namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Says which of its tool windows a package makes without holding up the window.
/// </summary>
public interface IVsAsyncToolWindowFactoryProvider
{
    IVsAsyncToolWindowFactory GetAsyncToolWindowFactory(Guid toolWindowType);
}
