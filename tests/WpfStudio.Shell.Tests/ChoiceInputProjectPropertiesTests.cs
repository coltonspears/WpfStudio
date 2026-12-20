using WpfStudio.App.Features.ProjectProperties;
using WpfStudio.Core.Projects;

namespace WpfStudio.Shell.Tests;

/// <summary>The launch profile form's pickers and marks: variable names, the program and the working folder.</summary>
public sealed partial class ProjectPropertiesViewModelTests
{
    private static async Task WaitForAsync(Func<bool> condition, string what)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        while (!condition())
        {
            try
            {
                await Task.Delay(20, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                Assert.Fail("Timed out waiting for " + what);
            }
        }
    }

    [Fact]
    public async Task AVariableThatWouldBeDroppedOrRefusedHoldsApplyAndAGoodOneIsWrittenAsTyped()
    {
        await _properties.OpenAsync(_projectPath);
        _properties.SelectedPage = ProjectPropertyCatalog.DebugPage;
        _properties.AddProfileCommand.Execute(null);
        var profile = _properties.SelectedProfile!;
        profile.AddEnvironmentVariableCommand.Execute(null);
        var row = Assert.Single(profile.EnvironmentVariables);
        Assert.Equal("", profile.Error);

        row.Value = "Development";
        Assert.Contains("no variable name", profile.Error, StringComparison.Ordinal);
        Assert.False(_properties.ApplyCommand.CanExecute(null));
        row.Name = "DOTNET_ENVIRONMENT=Development";
        Assert.Contains("cannot be a variable name", profile.Error, StringComparison.Ordinal);
        Assert.False(_properties.ApplyCommand.CanExecute(null));

        row.Name = "DOTNET_ENVIRONMENT";
        Assert.Equal("", profile.Error);
        Assert.True(_properties.ApplyCommand.CanExecute(null));
        await _properties.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("\"DOTNET_ENVIRONMENT\": \"Development\"", File.ReadAllText(LaunchPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWellKnownVariableOffersItsValuesAndKeepsASavedValueThatIsNotOneOfThem()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LaunchPath)!);
        File.WriteAllText(LaunchPath, "{\r\n  \"profiles\": {\r\n    \"Shop\": {\r\n      \"commandName\": \"Project\",\r\n      \"environmentVariables\": {\r\n"
            + "        \"ASPNETCORE_ENVIRONMENT\": \"Qa\",\r\n        \"SHOP_MODE\": \"fast\"\r\n      }\r\n    }\r\n  }\r\n}\r\n");
        await _properties.OpenAsync(_projectPath);
        var profile = Assert.Single(_properties.Profiles);
        var environment = profile.EnvironmentVariables.Single(row => row.Name == "ASPNETCORE_ENVIRONMENT");
        Assert.Equal(["Development", "Staging", "Production"], environment.ValueChoices.Items);
        Assert.Equal("Qa", environment.ValueChoices.Text);
        var mode = profile.EnvironmentVariables.Single(row => row.Name == "SHOP_MODE");
        Assert.False(mode.ValueChoices.HasItems);
        Assert.Equal("fast", mode.Value);
        Assert.False(_properties.HasChanges);

        environment.ValueChoices.Text = "Staging";
        Assert.Equal("Staging", environment.Value);
        Assert.True(_properties.HasChanges);
        // A name typed later offers that variable's values; the value typed before stays until another is chosen.
        mode.Name = "DOTNET_gcServer";
        Assert.Equal(["0", "1"], mode.ValueChoices.Items);
        Assert.Equal("fast", mode.ValueChoices.Text);
        mode.ValueChoices.Text = "1";
        await _properties.ApplyCommand.ExecuteAsync(null);
        var written = File.ReadAllText(LaunchPath);
        Assert.Contains("\"ASPNETCORE_ENVIRONMENT\": \"Staging\"", written, StringComparison.Ordinal);
        Assert.Contains("\"DOTNET_gcServer\": \"1\"", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProgramOrWorkingFolderThatIsNotThereIsMarkedWithoutHoldingApply()
    {
        await _properties.OpenAsync(_projectPath);
        _properties.SelectedPage = ProjectPropertyCatalog.DebugPage;
        _properties.AddProfileCommand.Execute(null);
        var profile = _properties.SelectedProfile!;
        profile.CommandName = LaunchProfileItem.ExecutableCommand;

        profile.ExecutablePath = "tools/host.exe";
        profile.WorkingDirectory = "run";
        await WaitForAsync(() => profile.ExecutableNote.Length > 0 && profile.WorkingDirectoryNote.Length > 0, "both paths to be marked");
        Assert.Contains("no file at this path", profile.ExecutableNote, StringComparison.Ordinal);
        Assert.Contains("no folder at this path", profile.WorkingDirectoryNote, StringComparison.Ordinal);
        // The program may be built later, so the marks are warnings: Apply stays offered.
        Assert.Equal("", profile.Error);
        Assert.True(_properties.ApplyCommand.CanExecute(null));

        // Relative paths are read from the project's folder, as the launch reads them.
        Directory.CreateDirectory(Path.Combine(_folder, "tools"));
        File.WriteAllText(Path.Combine(_folder, "tools", "host.exe"), "");
        Directory.CreateDirectory(Path.Combine(_folder, "run"));
        profile.ExecutablePath = "tools/host.exe ";
        profile.WorkingDirectory = "run ";
        await WaitForAsync(() => profile.ExecutableNote.Length == 0 && profile.WorkingDirectoryNote.Length == 0, "both paths to be accepted");
        profile.ExecutablePath = "tools/host.exe";
        profile.WorkingDirectory = "run";

        await _properties.ApplyCommand.ExecuteAsync(null);
        var written = File.ReadAllText(LaunchPath);
        Assert.Contains("\"executablePath\": \"tools/host.exe\"", written, StringComparison.Ordinal);
        Assert.Contains("\"workingDirectory\": \"run\"", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProfileReadFromTheFileHasItsPathsMarkedWhenThePageOpens()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LaunchPath)!);
        File.WriteAllText(LaunchPath, "{\r\n  \"profiles\": {\r\n    \"Host\": {\r\n      \"commandName\": \"Executable\",\r\n      \"executablePath\": \"missing.exe\",\r\n      \"workingDirectory\": \"$(OutDir)\"\r\n    }\r\n  }\r\n}\r\n");
        await _properties.OpenAsync(_projectPath);
        var profile = Assert.Single(_properties.Profiles);
        await WaitForAsync(() => profile.ExecutableNote.Length > 0, "the missing program to be marked");
        // A folder named by a property is the launch's to expand, so it is not marked.
        Assert.Equal("", profile.WorkingDirectoryNote);
        Assert.False(_properties.HasChanges);
    }
}
