using WpfStudio.App.Features.Testing;

namespace WpfStudio.App.ViewModels;

/// <summary>The shell as Run affected tests sees it.</summary>
public sealed partial class ShellViewModel : IAffectedTestsHost
{
    Task<IReadOnlyList<string>?> IAffectedTestsHost.GetChangesSinceCommitAsync(CancellationToken cancel) =>
        Workspace?.Path is { } path ? Features.GitService.GetChangedFilesAsync(path, cancel) : Task.FromResult<IReadOnlyList<string>?>(null);

    void IBuildAndLaunchHost.BuildSucceeded() => Tests.BuildSucceeded();
}
