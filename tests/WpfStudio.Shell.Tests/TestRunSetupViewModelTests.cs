using WpfStudio.App.Features.Testing;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Shell.Tests;

/// <summary>The run setup form of the Tests pane, against a host that stands in for the pane.</summary>
public sealed class TestRunSetupViewModelTests
{
    private sealed class Host : ITestRunSetupHost
    {
        public string? WorkspacePath { get; set; } = Path.Combine(Path.GetTempPath(), "Shop", "Shop.sln");
        public IReadOnlyList<string> Configurations { get; set; } = ["Debug", "Release", "Staging"];
        public string ToolbarConfiguration => "Debug";
        public IReadOnlyList<string> TestProjectPaths => [Path.Combine(Path.GetTempPath(), "Shop", "Shop.Tests.csproj")];
        public List<TestRunSetup> Changes { get; } = [];
        public string? Picked { get; set; }
        public bool IsClosed { get; private set; }
        public IReadOnlyList<TestRunSetupProject> Projects { get; set; } = [];
        public Task<IReadOnlyList<TestRunSetupProject>> InspectTestProjectsAsync(CancellationToken cancel) => Task.FromResult(Projects);
        public Task<string?> PickRunSettingsAsync(string? folder) => Task.FromResult(Picked);
        public void RunSetupChanged(TestRunSetup setup) => Changes.Add(setup);
        public void Close() => IsClosed = true;
    }

    // A value a test sets in the environment. Built from parts so that it is plainly not a real credential.
    private static string Value() => string.Concat("probe", "-value-", "4711");

    [Fact]
    public void EachChangeAppliesAtOnceAndAWrongNameIsLeftOutUntilItIsRight()
    {
        var host = new Host();
        var setup = new TestRunSetupViewModel(host);
        setup.AddVariableCommand.Execute(null);
        var row = Assert.Single(setup.Variables);
        row.Name = " SHOP_DB";
        Assert.Equal("Remove the spaces around the name", row.Error);
        Assert.Empty(setup.Applied.Variables);

        row.Name = "SHOP_DB";
        row.Value = Value();
        Assert.Null(row.Error);
        Assert.Equal([new TestRunSetupVariable("SHOP_DB", Value())], setup.Applied.Variables);

        setup.AddVariableCommand.Execute(null);
        setup.Variables[1].Name = "shop_db";
        Assert.Equal("This name is already set above", setup.Variables[1].Error);
        setup.Variables[1].Name = "A=B";
        Assert.Equal("A name cannot contain =", setup.Variables[1].Error);
        Assert.Single(setup.Applied.Variables);

        setup.RemoveVariableCommand.Execute(row);
        Assert.Equal("A name cannot contain =", setup.Variables[0].Error);
        Assert.Empty(setup.Applied.Variables);
        Assert.Same(setup.Applied, host.Changes[^1]);
    }

    [Fact]
    public void TheCommandIsShownWithTheVariablesNamedAndTheirValuesHidden()
    {
        var setup = new TestRunSetupViewModel(new Host());
        setup.AddVariableCommand.Execute(null);
        setup.Variables[0].Name = "SHOP_DB";
        setup.Variables[0].Value = Value();
        setup.ExtraArguments = "--blame-hang --blame-hang-timeout 5m";
        setup.SelectedConfiguration = "Release";

        Assert.StartsWith("dotnet test Shop.Tests.csproj --no-build --nologo --configuration Release", setup.CommandPreview, StringComparison.Ordinal);
        Assert.Contains("--blame-hang --blame-hang-timeout 5m", setup.CommandPreview, StringComparison.Ordinal);
        Assert.EndsWith("Environment: SHOP_DB (values not shown)", setup.CommandPreview, StringComparison.Ordinal);
        Assert.DoesNotContain(Value(), setup.CommandPreview, StringComparison.Ordinal);
        Assert.Equal(("Release", "--blame-hang --blame-hang-timeout 5m"), (setup.Applied.Configuration, setup.Applied.ExtraArguments));
    }

    [Fact]
    public async Task ASettingsFileIsChosenByBrowsingAndCancellingKeepsTheLastChoice()
    {
        var host = new Host { Picked = Path.Combine(Path.GetTempPath(), "Shop", "ci.runsettings") };
        var setup = new TestRunSetupViewModel(host);
        Assert.Equal(["None", "Browse…"], setup.SettingsChoices.Select(choice => choice.Label));

        setup.SelectedSettings = setup.SettingsChoices[^1];
        await WaitForAsync(() => setup.SelectedSettings?.Kind == TestRunSetupChoiceKind.File);
        Assert.Equal(host.Picked, setup.Applied.SettingsFile);
        Assert.Equal(["None", "ci.runsettings", "Browse…"], setup.SettingsChoices.Select(choice => choice.Label));

        host.Picked = null;
        var chosen = setup.SelectedSettings;
        setup.SelectedSettings = setup.SettingsChoices[^1];
        await WaitForAsync(() => setup.SelectedSettings?.Kind != TestRunSetupChoiceKind.Browse);
        Assert.Same(chosen, setup.SelectedSettings);

        setup.SelectedSettings = setup.SettingsChoices[0];
        Assert.Null(setup.Applied.SettingsFile);
    }

    [Fact]
    public async Task TheProjectsFillTheFrameworksAndSayWhatTheyUse()
    {
        var host = new Host
        {
            Projects =
            [
                new(Path.Combine(Path.GetTempPath(), "Shop", "Shop.Tests.csproj"), TestRunSetupRunner.VSTest, ["net8.0", "net10.0"], Path.Combine(Path.GetTempPath(), "Shop", "shop.runsettings")),
                new(Path.Combine(Path.GetTempPath(), "Shop", "Shop.Platform.csproj"), TestRunSetupRunner.TestingPlatform, ["net10.0"]),
            ]
        };
        var setup = new TestRunSetupViewModel(host);
        await setup.OpenedAsync();
        Assert.Equal(["", "Debug", "Release", "Staging"], setup.ConfigurationChoices.Select(choice => choice.Value));
        Assert.Equal(["All", "net10.0", "net8.0"], setup.FrameworkChoices.Select(choice => choice.Label));
        Assert.Equal("From the project (shop.runsettings)", setup.SettingsChoices[0].Label);
        Assert.Contains("Shop.Platform: Microsoft.Testing.Platform.", setup.PlatformNote, StringComparison.Ordinal);

        setup.SelectedFramework = "net8.0";
        Assert.Equal("net8.0", setup.Applied.Framework);
        Assert.Contains("--framework net8.0", setup.CommandPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void ASavedSetupIsShownAndAValueThatCouldNotBeReadIsMarked()
    {
        var host = new Host();
        var setup = new TestRunSetupViewModel(host);
        var file = Path.Combine(Path.GetTempPath(), "Shop", "tests", "ci.runsettings");
        setup.Load(new(file, [new("SHOP_DB", ""), new("SHOP_MODE", "fast")], "Release", "net8.0", "--blame"), ["SHOP_DB"]);

        Assert.Equal(file, setup.SelectedSettings?.Path);
        Assert.Equal(Path.Combine("tests", "ci.runsettings"), setup.SelectedSettings?.Label);
        Assert.Equal([true, false], setup.Variables.Select(row => row.IsUnreadable));
        Assert.Contains("SHOP_DB", setup.UnreadableNote, StringComparison.Ordinal);
        Assert.Equal(("Release", "net8.0", "--blame"), (setup.SelectedConfiguration, setup.SelectedFramework, setup.ExtraArguments));
        Assert.True(setup.Applied.IsActive);

        setup.Variables[0].Value = Value();
        Assert.False(setup.Variables[0].IsUnreadable);

        setup.ClearCommand.Execute(null);
        Assert.Equal(TestRunSetup.None.IsActive, setup.Applied.IsActive);
        Assert.Empty(setup.Variables);
        Assert.Equal(TestRunSetupChoiceKind.Default, setup.SelectedSettings?.Kind);

        setup.CloseCommand.Execute(null);
        Assert.True(host.IsClosed);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }
}
