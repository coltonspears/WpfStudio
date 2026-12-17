using System.Security.Cryptography;
using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>The cleanup request through a real language worker: evaluated files, open buffers and the C# beside them.</summary>
public sealed class XamlCleanupIntegrationTests
{
    private const string View = """
        <Window x:Class="Fixture.MainWindow"
                xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                xmlns:unused="clr-namespace:System;assembly=mscorlib">
            <Window.Resources>
                <SolidColorBrush x:Key="Used" Color="Red"/>
                <SolidColorBrush x:Key="Spare" Color="Blue"/>
                <SolidColorBrush x:Key="FromCode" Color="Green"/>
            </Window.Resources>
            <StackPanel>
                <Button x:Name="Save" Background="{StaticResource Used}"/>
                <Button x:Name="Cancel" Foreground="{StaticResource Later}"/>
            </StackPanel>
        </Window>
        """;

    [Fact]
    public async Task FindsUnusedXamlInAnEvaluatedProjectAndPrefersOpenBuffers()
    {
        string directory = Path.Combine(Path.GetTempPath(), "WpfStudio-XamlCleanup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string project = Path.Combine(directory, "App.csproj");
        string view = Path.Combine(directory, "MainWindow.xaml");
        await File.WriteAllTextAsync(project, "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>WinExe</OutputType></PropertyGroup><ItemGroup><None Include='*.xaml' /></ItemGroup></Project>");
        await File.WriteAllTextAsync(view, View);
        // Without an application in the solution, a key declared nowhere could come from one, and is not reported.
        await File.WriteAllTextAsync(Path.Combine(directory, "App.xaml"),
            "<Application x:Class=\"Fixture.App\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><Application.Resources/></Application>");
        await File.WriteAllTextAsync(Path.Combine(directory, "MainWindow.cs"),
            "namespace Fixture; public partial class MainWindow { object Brush() => FindResource(\"FromCode\"); void Go() => Save.Focus(); object Save = new(); }");
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await using var client = new WorkspaceClient();
        var loaded = await client.LoadAsync(new(project));
        Assert.DoesNotContain(loaded.Issues, issue => issue.Severity == "Error");

        var result = await client.AnalyzeXamlCleanupAsync(new(7, []));
        Assert.True(result.Accepted, result.Status);
        Assert.Equal(7, result.Generation);
        Assert.Equal(2, result.XamlFiles);
        Assert.Equal(1, result.Projects);
        var unused = Assert.Single(result.Findings, finding => finding.Kind == XamlCleanupKinds.UnusedResource);
        Assert.Equal("Spare", unused.Subject);
        Assert.Equal("Certain", unused.Confidence);
        Assert.Equal(Hash(View), unused.TextHash);
        Assert.Equal("Cancel", Assert.Single(result.Findings, finding => finding.Kind == XamlCleanupKinds.UnusedName).Subject);
        Assert.Equal("unused", Assert.Single(result.Findings, finding => finding.Kind == XamlCleanupKinds.UnusedNamespace).Subject);
        var missing = Assert.Single(result.Findings, finding => finding.Kind == XamlCleanupKinds.WillFail);
        Assert.Equal(("Later", "Likely"), (missing.Subject, missing.Confidence));
        Assert.DoesNotContain("<SolidColorBrush x:Key=\"Spare\"", XamlCleanupEdits.Apply(View, [(unused.RemoveStart, unused.RemoveLength)]));

        // An open, unsaved buffer stands in for the file.
        string edited = View.Replace("{StaticResource Used}", "{StaticResource Spare}", StringComparison.Ordinal);
        var open = await client.AnalyzeXamlCleanupAsync(new(8, [new(view, edited, 3)]));
        var now = Assert.Single(open.Findings, finding => finding.Kind == XamlCleanupKinds.UnusedResource);
        Assert.Equal("Used", now.Subject);
        Assert.Equal(Hash(edited), now.TextHash);
        Assert.Equal(View, await File.ReadAllTextAsync(view));

        var elsewhere = await client.AnalyzeXamlCleanupAsync(new(9, [], Path.Combine(directory, "Other.csproj")));
        Assert.False(elsewhere.Accepted);
    }

    [Fact]
    public async Task XamlNoProjectItemIncludesMakesEveryFindingLikely()
    {
        string directory = Path.Combine(Path.GetTempPath(), "WpfStudio-XamlCleanupLoose-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "Loose"));
        string project = Path.Combine(directory, "App.csproj");
        // Loaded at run time with XamlReader, and no item includes it: whatever it uses is never seen.
        await File.WriteAllTextAsync(project, "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>WinExe</OutputType></PropertyGroup><ItemGroup><None Remove='Loose/**' /></ItemGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(directory, "MainWindow.xaml"), View);
        await File.WriteAllTextAsync(Path.Combine(directory, "App.xaml"),
            "<Application x:Class=\"Fixture.App\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><Application.Resources/></Application>");
        await File.WriteAllTextAsync(Path.Combine(directory, "Loose", "Dialog.xaml"),
            "<Border xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Background=\"{StaticResource Spare}\"/>");
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await using var client = new WorkspaceClient();
        var loaded = await client.LoadAsync(new(project));
        Assert.DoesNotContain(loaded.Issues, issue => issue.Severity == "Error");

        var result = await client.AnalyzeXamlCleanupAsync(new(1, []));
        Assert.True(result.Accepted, result.Status);
        Assert.Equal(2, result.XamlFiles);
        Assert.Contains(result.Limits!, limit => limit.Contains("belongs to no project item", StringComparison.Ordinal));
        var spare = Assert.Single(result.Findings, finding => finding.Subject == "Spare");
        Assert.Equal(("Likely", -1), (spare.Confidence, spare.RemoveStart));
        Assert.All(result.Findings.Where(finding => finding.Kind is XamlCleanupKinds.UnusedResource or XamlCleanupKinds.UnusedName),
            finding => Assert.Equal(("Likely", -1), (finding.Confidence, finding.RemoveStart)));
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
