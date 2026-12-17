using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>What the API client asks of the shell beyond opening a file: going to the code a request was found in.</summary>
public sealed partial class ShellViewModel
{
    void IStudioToolsHost.OpenFileAt(string path, int line, int column) => GuardAsync(() => NavigateAsync(path, line, column)).Forget(ReportBackgroundFault);
}
