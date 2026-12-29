using System.Windows;
using System.Windows.Shell;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

public sealed class TaskbarWorkTests
{
    [Fact]
    public Task AFailureShowsUntilTheUserComes() => WpfTest.RunAsync(() =>
    {
        // Never shown, so it is not active and nothing appears in the taskbar.
        var window = new Window();
        TaskbarWork.SetState(window, TaskbarState.Working);
        Assert.Equal(TaskbarItemProgressState.Indeterminate, window.TaskbarItemInfo.ProgressState);
        TaskbarWork.SetState(window, TaskbarState.Failed);
        Assert.Equal(TaskbarItemProgressState.Error, window.TaskbarItemInfo.ProgressState);
        Assert.Equal(1, window.TaskbarItemInfo.ProgressValue);
        TaskbarWork.SetState(window, TaskbarState.None);
        Assert.Equal(TaskbarItemProgressState.None, window.TaskbarItemInfo.ProgressState);
        window.Close();
    });

    [Fact]
    public Task RecentSolutionsStartTheProgramWithTheirPath() => WpfTest.RunAsync(() =>
    {
        var list = RecentSolutionsJumpList.Create(@"C:\Tools\WpfStudio.exe", [@"C:\My code\Shop.slnx"]);
        var task = Assert.IsType<JumpTask>(Assert.Single(list.JumpItems));
        Assert.Equal(("Shop", "\"C:\\My code\\Shop.slnx\"", @"C:\Tools\WpfStudio.exe"), (task.Title, task.Arguments, task.ApplicationPath));
        Assert.False(list.ShowRecentCategory);
    });
}
