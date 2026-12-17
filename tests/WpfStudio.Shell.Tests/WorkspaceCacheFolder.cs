namespace WpfStudio.Shell.Tests;

/// <summary>
/// The collection of the tests that point the saved project models at a folder of their own. The folder is named by an
/// environment variable of the whole test process. Test classes run side by side, so two such tests at once change the
/// variable under each other, and a workspace then opens from the other test's folder, or from the shared one, where
/// its saved model is not. In one collection they run one after the other, as the same tests of the worker already do.
/// </summary>
public static class WorkspaceCacheFolder
{
    public const string Collection = "Workspace cache folder";
}
