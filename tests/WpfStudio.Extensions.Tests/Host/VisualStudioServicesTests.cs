using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Services;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

[Collection(HostCollection.Name)]
public sealed class VisualStudioServicesTests(UiThread ui)
{
    [Fact]
    public Task OutputGoesToThePaneWithItsName() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var output = Get<SVsOutputWindow, IVsOutputWindow>();
        var id = Guid.NewGuid();
        output.CreatePane(ref id, "Mine", 1, 1);

        ErrorHandler.ThrowOnFailure(output.GetPane(ref id, out var pane));
        pane.OutputStringThreadSafe("one\n");
        pane.Activate();

        Assert.Equal("one\n", host.Ide.Outputs["Mine"]);
        Assert.Contains("output Mine", host.Ide.Calls);
    });

    [Theory]
    [InlineData(OLEMSGBUTTON.OLEMSGBUTTON_YESNO, 0, 6)]
    [InlineData(OLEMSGBUTTON.OLEMSGBUTTON_YESNO, 1, 7)]
    [InlineData(OLEMSGBUTTON.OLEMSGBUTTON_YESNOCANCEL, -1, 2)]
    [InlineData(OLEMSGBUTTON.OLEMSGBUTTON_OK, -1, 1)]
    public Task MessageBoxGivesTheNumberOfTheButton(OLEMSGBUTTON buttons, int answer, int result) => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Ide.Answer = answer;

        var given = VsShellUtilities.ShowMessageBox(
            ServiceProvider.GlobalProvider, "Really?", "Sample", OLEMSGICON.OLEMSGICON_WARNING, buttons, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);

        Assert.Equal(result, given);
        Assert.Equal("Really?", host.Ide.Question?.Text);
    });

    [Fact]
    public Task InfoBarTellsWhichActionWasClicked() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        ErrorHandler.ThrowOnFailure(Get<SVsShell, IVsShell>().GetProperty((int)__VSSPROPID7.VSSPROPID_MainWindowInfoBarHost, out var place));
        var bar = Get<SVsInfoBarUIFactory, IVsInfoBarUIFactory>().CreateInfoBar(new InfoBarModel("There is news.", [new InfoBarHyperlink("Show")]));
        var clicks = new InfoBarClicks();
        bar.Advise(clicks, out _);

        ((IVsInfoBarHost)place).AddInfoBar(bar);
        await host.Ide.InfoBar!.Actions.Single().RunAsync();
        bar.Close();

        Assert.Equal(["Show", "closed"], clicks.Seen);
    });

    [Fact]
    public Task SettingsNeedTheirCollectionAndThenStay() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var store = new Microsoft.VisualStudio.Shell.Settings.ShellSettingsManager(ServiceProvider.GlobalProvider).GetWritableSettingsStore(SettingsScope.UserSettings);
        Assert.Throws<ArgumentException>(() => store.SetString("Sample", "Name", "Ada"));

        store.CreateCollection(@"Sample\Inner");
        store.SetInt32(@"Sample\Inner", "Count", 3);

        Assert.Equal(3, store.GetInt32(@"Sample\Inner", "Count"));
        Assert.Equal(7, store.GetInt32(@"Sample\Inner", "Other", 7));
        Assert.Equal(["Inner"], store.GetSubCollectionNames("Sample"));
        Assert.True(store.DeleteCollection("Sample"));
        Assert.False(store.CollectionExists(@"Sample\Inner"));
    });

    [Fact]
    public Task MissingServiceIsReportedOnce() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var table = host.Get<ServiceTable>();

        Assert.Null(table.GetService(typeof(VisualStudioServicesTests)));
        Assert.Null(table.GetService(typeof(VisualStudioServicesTests)));

        Assert.Equal(typeof(VisualStudioServicesTests).FullName, Assert.Single(table.Missing));
    });

    [Fact]
    public Task PostedCommandRunsTheWindowsOwn() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var set = VSConstants.GUID_VSStandardCommandSet97;
        object argument = "";

        Get<SVsUIShell, IVsUIShell>().PostExecCommand(ref set, 224, 0, ref argument);
        Assert.DoesNotContain("run File.SaveAll", host.Ide.Calls);
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        Assert.Contains("run File.SaveAll", host.Ide.Calls);
    });

    private static TInterface Get<TService, TInterface>()
        where TInterface : class =>
        ServiceProvider.GlobalProvider.GetService(typeof(TService)) as TInterface ?? throw new InvalidOperationException($"There is no {typeof(TService).Name}.");

    private sealed class InfoBarClicks : IVsInfoBarUIEvents
    {
        public List<string> Seen { get; } = [];

        public void OnClosed(IVsInfoBarUIElement infoBarUIElement) => Seen.Add("closed");

        public void OnActionItemClicked(IVsInfoBarUIElement infoBarUIElement, IVsInfoBarActionItem actionItem) => Seen.Add(actionItem.Text);
    }
}
