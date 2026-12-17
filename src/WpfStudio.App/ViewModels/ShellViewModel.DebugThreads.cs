using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.DebugThreads;

namespace WpfStudio.App.ViewModels;

/// <summary>Debug > Threads and stacks: every thread of the stopped program with its stack and what it is doing.</summary>
public sealed partial class ShellViewModel : IDebugThreadsHost
{
    public DebugThreadsViewModel DebugThreads => field ??= new(this, new DebugThreadsDebuggerSource(Debugger, _dispatcher), _clipboard);

    [RelayCommand] private Task ShowDebugThreadsAsync() => GuardAsync(DebugThreads.OpenAsync);

    string? IDebugThreadsHost.SolutionDirectory => Workspace?.Path is { Length: > 0 } path ? (Directory.Exists(path) ? path : Path.GetDirectoryName(path)) : null;
    void IDebugThreadsHost.ShowStatus(string status) => Status = status;

    void IDebugThreadsHost.DebugThreadsOpenChanged()
    {
        if (DebugThreads.IsOpen) Designer.IsOverlayOpen = true;
        else UpdateDesignerOverlay();
    }
}
