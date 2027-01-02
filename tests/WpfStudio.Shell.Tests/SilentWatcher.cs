using WpfStudio.App.Services;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Tells nothing of what happens on disk, for a test that decides itself what the shell hears and when.
/// </summary>
internal sealed class SilentWatcher : IKnownSourceWatcher, IOpenDocumentWatcher
{
    public string? Status => null;

    public void Watch(IEnumerable<string> paths)
    {
    }

    public void Dispose()
    {
    }
}
