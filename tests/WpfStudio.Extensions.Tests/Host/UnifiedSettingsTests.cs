using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Contributions.Settings;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The settings that extensions describe in files.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class UnifiedSettingsTests(UiThread ui)
{
    private const string Size = "tools.sample.size";
    private const string Loud = "tools.sample.isLoud";

    [Fact]
    public Task GetValueNobodyChangedItIsTheDefault() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var reader = Manager().GetReader();

        Assert.Equal(4, reader.GetValueOrThrow<int>(Size));
        Assert.True(reader.GetValue<bool>(Loud).Value);
        Assert.Equal(["one", "two"], reader.GetArrayOrThrow<string>("tools.sample.words"));
        Assert.Equal(SettingRetrievalOutcome.NotPersisted, reader.GetValue<int>(Size, SettingReadOptions.NoFallbackToDefault).Outcome);
    });

    [Fact]
    public Task GetValueOfAnUnknownSettingFails() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var reader = Manager().GetReader();

        Assert.Equal(SettingRetrievalOutcome.NotRegistered, reader.GetValue<int>("tools.other").Outcome);
        Assert.Throws<SettingNotRegisteredException>(() => reader.GetValueOrThrow<int>("tools.other"));
        Assert.Equal(SettingRetrievalOutcome.InvalidType, reader.GetValue<Guid>(Loud).Outcome);
    });

    [Fact]
    public Task CommitTellsThoseWhoWaitForTheSetting() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var manager = Manager();
        var source = Guid.NewGuid();
        List<SettingsUpdate> updates = [];
        List<SettingsUpdate> others = [];
        var subscription = manager.GetReader().SubscribeToChanges(updates.Add, "tools.sample.*");
        manager.GetReader().SubscribeToChanges(others.Add, Loud);

        var writer = manager.GetWriter("Test", source);
        var change = writer.EnqueueChange(Size, 7);
        Assert.Empty(updates);
        var commit = writer.RequestCommit("Make it bigger");

        Assert.Equal((SettingChangeOutcome.PendingCommit, true), (change.Outcome, change.CommitWillChangeEffectiveValue));
        Assert.Equal(SettingCommitOutcome.Success, commit.Outcome);
        Assert.Equal(7, manager.GetReader().GetValueOrThrow<int>(Size));
        var update = Assert.Single(updates);
        Assert.Equal(source, update.EventSource);
        Assert.Equal([Size], update.ChangedSettingMonikers);
        Assert.Empty(others);

        subscription.Dispose();
        writer.EnqueueChange(Size, 5);
        writer.RequestCommit("Make it smaller");
        Assert.Single(updates);
    });

    [Fact]
    public Task EnqueueChangeOfAWrongValueIsRefused() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var writer = Manager().GetWriter("Test");

        Assert.Equal(SettingChangeOutcome.InvalidValue, writer.EnqueueChange(Size, 9).Outcome);
        Assert.Equal(SettingChangeOutcome.InvalidValue, writer.EnqueueChange(Size, "big").Outcome);
        Assert.Equal(SettingChangeOutcome.InvalidValue, writer.EnqueueChange("tools.sample.colors.main", "green").Outcome);
        Assert.Equal(SettingCommitOutcome.NoChangesQueued, writer.RequestCommit("Nothing").Outcome);
    });

    [Fact]
    public Task OptionsPageChangesWhatExtensionsRead() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        List<SettingsUpdate> updates = [];
        Manager().GetReader().SubscribeToChanges(updates.Add, "*");
        var page = host.Get<IContributionRegistry>().OptionsPages.Single(page => page.Id == "tools.sample");

        var form = Assert.IsType<SettingsForm>(await page.Handler.OpenAsync());
        var settings = Assert.Single(form.Groups).Settings;
        Assert.Equal(["Loud", "Size"], settings.Select(setting => setting.Name));
        Assert.True(Assert.IsType<SwitchSetting>(settings[0]).IsOn);
        settings[1].Text = "twelve";
        Assert.Equal("This has to be a whole number.", settings[1].Problem);
        settings[1].Text = "12";
        Assert.Equal("This can't be more than 8.", settings[1].Problem);
        settings[1].Text = "6";
        Assert.Empty(settings[1].Problem);
        Assert.Equal(4, Manager().GetReader().GetValueOrThrow<int>(Size));
        Assert.True(await page.Handler.ApplyAsync());

        Assert.Equal(6, Manager().GetReader().GetValueOrThrow<int>(Size));
        Assert.Equal([Size], Assert.Single(updates).ChangedSettingMonikers);
    });

    [Fact]
    public Task OptionsPageShowsTheNamesOfChoices() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var page = host.Get<IContributionRegistry>().OptionsPages.Single(page => page.Id == "tools.sample.colors");

        var form = Assert.IsType<SettingsForm>(await page.Handler.OpenAsync());
        var color = Assert.IsType<ChoiceSetting>(Assert.Single(Assert.Single(form.Groups).Settings));
        Assert.Equal(["Red like a rose", "Blue like the sky"], color.Choices);
        Assert.Equal("Red like a rose", color.Text);
        color.Text = "Blue like the sky";
        await page.Handler.ApplyAsync();

        Assert.Equal("blue", Manager().GetReader().GetValueOrThrow<string>("tools.sample.colors.main"));
    });

    // Extensions carry a type of their own with this id, because the package that has it isn't one that they reference.
    private static ISettingsManager Manager() =>
        ServiceProvider.GlobalProvider.GetService(typeof(OwnKey)) as ISettingsManager ?? throw new InvalidOperationException("There are no such settings.");

    private static async Task<RunningHost> StartAsync()
    {
        var host = await RunningHost.StartAsync();
        await host.InstallAsync("Settings.vsix", SampleExtension.WriteSettings);

        return host;
    }

    [Guid("E3684F31-344E-42EA-9047-B620FDC7AC25")]
    private interface OwnKey;
}
