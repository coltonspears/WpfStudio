using WpfStudio.App.Features.ProjectProperties;
using WpfStudio.App.Services;

namespace WpfStudio.App.ViewModels;

/// <summary>The Packages pane's Sign in… runs <c>dotnet restore --interactive</c> in a Terminal tab, the way Project properties runs its commands.</summary>
public sealed partial class ShellViewModel
{
    Task IStudioToolsHost.RunDotNetInTerminalAsync(string title, string workingDirectory, IReadOnlyList<string> arguments) =>
        ((IProjectPropertiesHost)this).RunDotNetInTerminalAsync(title, workingDirectory, arguments);
}
