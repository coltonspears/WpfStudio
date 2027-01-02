using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Options;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Contributions.Settings;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Host.Packages;

namespace WpfStudio.Extensions.Tests.Host;

[Collection(HostCollection.Name)]
public sealed class ExtensionHostTests(UiThread ui)
{
    private static readonly IdeState SolutionOpen = new() { Solution = @"C:\a\a.sln", Projects = [@"C:\a\a.csproj"] };

    [Fact]
    public Task CommandRunsThePackageAndShowsItsWindow() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        await host.Command.RunAsync();

        Assert.Contains("title Sample window", host.Ide.Calls);
        Assert.Contains("pane Extension:99999999-2222-3333-4444-555555555555", host.Ide.Calls);
    });

    [Fact]
    public Task CommandShowsAsItsTableSaysUntilThePackageRuns() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Command.Refresh();
        Assert.False(host.Command.IsVisible);

        host.Messenger.Send(new IdeStateChangedMessage(SolutionOpen));
        host.Command.Refresh();

        Assert.True(host.Command.IsVisible);
        Assert.Null(host.Package.Package);
    });

    [Fact]
    public Task CommandTakesItsTextFromTheRunningPackage() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        await host.Package.StartAsync();

        host.Command.Refresh();

        Assert.StartsWith("Ran ", host.Command.Title);
    });

    [Fact]
    public Task PackageStartsWhenTheStateItWaitsForComes() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        host.Messenger.Send(new IdeStateChangedMessage(SolutionOpen with { IsDebugging = true }));

        for (var attempt = 0; attempt < 200 && host.Package.Package is null; attempt++)
        {
            await Task.Delay(20);
        }

        Assert.NotNull(host.Package.Package);
    });

    [Fact]
    public Task PaneHoldsWhatTheExtensionMade() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var pane = host.Get<IContributionRegistry>().Panes.Single();

        var content = Assert.IsType<StackPanel>(await pane.Handler.CreateAsync(pane, default));

        var text = Assert.IsType<TextBlock>(content.Children[0]);
        Assert.Equal("This window comes from an extension.", text.Text);
        Assert.Equal("#FF112233", Application.Current.FindResource(Microsoft.VisualStudio.Shell.VsBrushes.ToolWindowTextKey).ToString());
    });

    [Fact]
    public Task OptionsPageKeepsWhatIsApplied() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var page = host.Get<IContributionRegistry>().OptionsPages.Single().Handler;
        var form = Assert.IsType<SettingsForm>(await page.OpenAsync(default));
        var fails = form.Groups.Single(group => group.Title == "Behaviour").Settings.OfType<SwitchSetting>().Single();

        fails.IsOn = true;
        Assert.True(await page.ApplyAsync(default));
        fails.IsOn = false;
        await page.CancelAsync(default);

        Assert.True(fails.IsOn);
        Assert.Equal("Whether the command fails.", fails.Detail);
    });

    [Fact]
    public Task FailureNamesTheExtensionItComesFrom() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var running = await host.Package.StartAsync();
        var page = running.FindDialogPage(running.GetType().Assembly.GetType("Sample.SampleOptions", throwOnError: true) ?? typeof(object));
        page.GetType().GetProperty("Fails")?.SetValue(page, true);

        var error = await Assert.ThrowsAnyAsync<Exception>(() => host.Command.RunAsync());

        Assert.Equal("Sample.Extension", host.Get<IExtensionHost>().OwnerOf(error));
        Assert.Null(host.Get<IExtensionHost>().OwnerOf(new InvalidOperationException("Not theirs")));
    });

    [Fact]
    public Task StartThatWentWellLeavesNothingBehind() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        await host.Package.StartAsync();
        var next = new StartRecord(host.Get<IOptions<ExtensionHostOptions>>());

        next.Open();

        Assert.Empty(next.Crashed);
    });
}
