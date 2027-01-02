using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Telemetry;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Packages;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The small helpers of the shell that extensions lean on.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class ShellHelperTests(UiThread ui)
{
    [Fact]
    public Task StartOnIdleBusyWindowRunsLater() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var hasRun = false;

        var work = ThreadHelper.JoinableTaskFactory.StartOnIdle(() => hasRun = true);
        var ranAtOnce = hasRun;
        await work;

        Assert.False(ranAtOnce);
        Assert.True(hasRun);
    });

    [Fact]
    public Task RunAsyncWithAPriorityGivesTheResult() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        var result = await ThreadHelper.JoinableTaskFactory.RunAsync(VsTaskRunContext.UIThreadIdlePriority, async () =>
        {
            await Task.Yield();

            return 7;
        });

        Assert.Equal(7, result);
    });

    [Fact]
    public Task GetGlobalServiceAsyncMissingServiceThrowsOnlyWhenAsked() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        Assert.NotNull(await ServiceProvider.GetGlobalServiceAsync<SVsShell, IVsShell>());
        Assert.Null(await ServiceProvider.GetGlobalServiceAsync<ShellHelperTests, IVsShell>(throwOnFailure: false));
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => ServiceProvider.GetGlobalServiceAsync<ShellHelperTests, IVsShell>());
    });

    [Theory]
    [InlineData(@"C:\Work\App\", @"C:\Work\App\Views\Main.xaml", @"Views\Main.xaml")]
    [InlineData(@"C:\Work\App\App.csproj", @"C:\Work\Shared\A.cs", @"..\Shared\A.cs")]
    public void MakeRelativeFileOrFolderStartsAtItsFolder(string from, string to, string expected) =>
        Assert.Equal(expected, PackageUtilities.MakeRelative(from, to));

    [Theory]
    [InlineData("A.cs", false)]
    [InlineData("A?.cs", true)]
    [InlineData(" ", true)]
    public void IsFileNameInvalidNameSaysWhetherAFileCanHaveIt(string name, bool isInvalid) =>
        Assert.Equal(isInvalid, PackageUtilities.IsFileNameInvalid(name));

    [Fact]
    public Task LoadPackageStringTextOfThePackageIsFoundByItsNumber() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        await host.Package.StartAsync();
        var shell = host.Service<SVsShell, IVsShell>();
        var package = new Guid("11111111-2222-3333-4444-555555555555");

        ErrorHandler.ThrowOnFailure(shell.LoadPackageString(ref package, 110, out var text));
        var missing = shell.LoadPackageString(ref package, 111, out _);

        Assert.Equal("Sample product", text);
        Assert.Equal(VSConstants.E_FAIL, missing);
    });

    [Fact]
    public Task RepositoryOpenStateFollowsTheWindow() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        // Written out as extensions have it, so that a wrong digit in the constant shows.
        var context = UIContext.FromUIContextGuid(new Guid("d8cdd15a-d1f0-4ad5-b0f4-2de654546d5b"));
        var before = context.IsActive;

        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { Repository = @"C:\Work" }));

        Assert.False(before);
        Assert.True(context.IsActive);
    });

    [Fact]
    public Task ScreenPlaceShownControlIsInPixelsOfTheScreen() => ui.RunAsync(() =>
    {
        var control = new Border { Width = 120, Height = 50, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var hidden = ScreenPlace.Of(control);
        var window = new Window { Content = control, Left = 40, Top = 30, Width = 300, Height = 200, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            var start = control.PointToScreen(default);
            var end = control.PointToScreen(new Point(120, 50));

            var place = ScreenPlace.Of(control);

            Assert.Null(hidden);
            Assert.NotNull(place);
            Assert.Equal((start.X, start.Y), (place.Left, place.Top));
            Assert.Equal(end.X - start.X, place.Width, tolerance: 1);
            Assert.Equal(end.Y - start.Y, place.Height, tolerance: 1);
        }
        finally
        {
            window.Close();
        }

        return Task.CompletedTask;
    });

    [Fact]
    public void PostEventAnyReportIsDropped()
    {
        var report = new TelemetryEvent("sample/opened");
        report.Properties["sample.count"] = 3;

        TelemetryService.DefaultSession.PostEvent(report);

        Assert.False(TelemetryService.DefaultSession.IsOptedIn);
        Assert.DoesNotContain(
            typeof(TelemetrySession).GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic),
            field => typeof(System.Collections.IEnumerable).IsAssignableFrom(field.FieldType));
    }
}
