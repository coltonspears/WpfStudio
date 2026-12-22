using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Find unused code and its removal through a real language worker: an evaluated WPF project, its XAML and its code-behind.</summary>
public sealed class UnusedCodeIntegrationTests
{
    private const string Window = """
        <Window x:Class="Fixture.MainWindow"
                xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
                xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                xmlns:local="clr-namespace:Fixture"
                mc:Ignorable="d"
                d:DataContext="{d:DesignInstance local:ShopViewModel}">
            <StackPanel>
                <TextBlock Text="{Binding Title}"/>
                <Button Click="OnSave"/>
            </StackPanel>
        </Window>
        """;

    private const string CodeBehind = """
        using System.Windows;
        namespace Fixture;
        public partial class MainWindow : Window
        {
            public MainWindow() => InitializeComponent();
            private void OnSave(object sender, RoutedEventArgs e) {}

            /// <summary>Wired to nothing.</summary>
            private void OnSpare(object sender, RoutedEventArgs e) {}
        }
        """;

    [Fact]
    public async Task FindsAndRemovesUnusedCodeOfAnEvaluatedWpfProject()
    {
        string directory = Path.Combine(Path.GetTempPath(), "WpfStudio-UnusedCode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string project = Path.Combine(directory, "Fixture.csproj"), codeBehind = Path.Combine(directory, "MainWindow.xaml.cs");
        await File.WriteAllTextAsync(project, "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><OutputType>WinExe</OutputType>"
            + "<UseWPF>true</UseWPF><EnableWindowsTargeting>true</EnableWindowsTargeting></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(directory, "MainWindow.xaml"), Window);
        await File.WriteAllTextAsync(codeBehind, CodeBehind);
        await File.WriteAllTextAsync(Path.Combine(directory, "ShopViewModel.cs"), "namespace Fixture; public class ShopViewModel { public string Title { get; set; } = \"\"; public int Spare { get; set; } }");
        await File.WriteAllTextAsync(Path.Combine(directory, "Program.cs"), "namespace Fixture; static class Program { [System.STAThread] static void Main() => new System.Windows.Application().Run(new MainWindow()); }");
        try
        {
            Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
            await using var client = new WorkspaceClient();
            var loaded = await client.LoadAsync(new(project));
            Assert.DoesNotContain(loaded.Issues, issue => issue.Severity == "Error");

            var report = await client.FindUnusedCodeAsync(new("run-1", project, null, new()));
            Assert.True(report.Accepted, report.Status);
            Assert.Equal(1, report.Projects);
            var spare = Assert.Single(report.Findings, finding => finding.Name == "OnSpare");
            Assert.Equal((UnusedCodeGroups.Unused, "Nothing refers to it", "Fixture"), (spare.Group, spare.Reason, spare.ProjectName));
            Assert.Equal(Path.GetFullPath(codeBehind), Path.GetFullPath(spare.Path));
            Assert.Single(report.Findings, finding => finding.Name == "Spare");
            Assert.DoesNotContain(report.Findings, finding => finding.Name is "OnSave" or "Title" or "MainWindow" or "ShopViewModel" or "Main");

            var other = await client.FindUnusedCodeAsync(new("run-2", Path.Combine(directory, "Other.csproj"), null, new()));
            Assert.False(other.Accepted);

            var removal = await client.RemoveUnusedCodeAsync(new([new(spare.Path, spare.Start, spare.Name, spare.Kind)]));
            var edits = Assert.Single(removal.Documents);
            Assert.NotNull(edits.ExpectedTextHash);
            string after = CodeBehind;
            foreach (var edit in edits.Edits.OrderByDescending(edit => edit.Start)) after = after.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.NewText);
            Assert.DoesNotContain("OnSpare", after, StringComparison.Ordinal);
            Assert.DoesNotContain("Wired to nothing", after, StringComparison.Ordinal);
            Assert.Contains("OnSave", after, StringComparison.Ordinal);
            // Nothing is written by the worker: the change review applies it.
            Assert.Equal(CodeBehind, await File.ReadAllTextAsync(codeBehind));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
