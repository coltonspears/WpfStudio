using System.Diagnostics;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Errors an edit causes in files and projects that are not open, against real projects loaded through MSBuild.</summary>
public sealed class ProjectErrorsTests : IAsyncLifetime
{
    private const string Store = "namespace Shop;\npublic class Store\n{\n    public void Save() { }\n}\n";
    private const string Window = "<Window x:Class=\"Desk.MainWindow\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <Button x:Name=\"SaveButton\" />\n</Window>\n";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-ProjectErrors-" + Guid.NewGuid().ToString("N"));
    private string Solution => Path.Combine(_directory, "Shop.slnx");
    private string In(string path) => Path.Combine(_directory, path);

    public async Task InitializeAsync()
    {
        const string library = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";
        await WriteAsync("Shop.slnx", "<Solution><Project Path=\"Core/Core.csproj\" /><Project Path=\"Desk/Desk.csproj\" /><Project Path=\"Apart/Apart.csproj\" /></Solution>");
        await WriteAsync("Core/Core.csproj", library);
        await WriteAsync("Core/Store.cs", Store);
        await WriteAsync("Core/Closed.cs", "namespace Shop;\npublic static class Closed { public static void Run(Store store) => store.Save(); }\n");
        await WriteAsync("Desk/Desk.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF></PropertyGroup><ItemGroup><ProjectReference Include=\"..\\Core\\Core.csproj\" /></ItemGroup></Project>");
        await WriteAsync("Desk/MainWindow.xaml", Window);
        await WriteAsync("Desk/MainWindow.xaml.cs", "namespace Desk;\npublic partial class MainWindow\n{\n    public MainWindow() { InitializeComponent(); SaveButton.IsEnabled = false; }\n}\n");
        await WriteAsync("Desk/Use.cs", "namespace Desk;\npublic static class Use\n{\n    public static void Run() => new Shop.Store().Save();\n}\n");
        // Nothing an edit to the other two can have caused.
        await WriteAsync("Apart/Apart.csproj", library);
        await WriteAsync("Apart/Broken.cs", "public class Broken { public int Value() => \"text\"; }\n");
        using var restore = Process.Start(new ProcessStartInfo("dotnet", "restore Shop.slnx --nologo -v q") { WorkingDirectory = _directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await restore.WaitForExitAsync();
        Assert.Equal(0, restore.ExitCode);
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException) { }
        return Task.CompletedTask;
    }

    private async Task WriteAsync(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(In(path))!);
        await File.WriteAllTextAsync(In(path), text);
    }

    /// <summary>What is known once nothing is left to check and the condition holds, so an answer from before an edit does not pass for the one after it.</summary>
    private static async Task<ProjectErrorsResult> SettledAsync(WorkspaceClient client, Func<ProjectErrorsResult, bool> expected)
    {
        var waited = Stopwatch.StartNew();
        ProjectErrorsResult result;
        while (!((result = await client.GetProjectErrorsAsync()).PendingProjects == 0 && expected(result)))
        {
            Assert.True(waited.Elapsed < TimeSpan.FromMinutes(2), $"{result.PendingProjects} pending: " + string.Join("; ", result.Errors));
            await Task.Delay(50);
        }
        return result;
    }

    private static string[] Files(ProjectErrorsResult result) => result.Errors.Select(error => Path.GetFileName(error.Path) ?? "").ToArray();

    [Fact]
    public async Task ADeclarationEditReportsWhatItBreaksInClosedFilesAndDependentProjectsUntilItIsUndone()
    {
        await using var client = new WorkspaceClient();
        await client.LoadAsync(new(Solution));
        int announced = 0;
        client.ProjectErrorsChanged += (_, _) => Interlocked.Increment(ref announced);
        await client.UpdateDocumentAsync(new(In("Core/Store.cs"), Store, 1));
        Assert.Empty((await SettledAsync(client, _ => true)).Errors);

        // The edit itself is fine, and its own analysis says so; the two callers are in files nobody opened.
        var renamed = Store.Replace("Save", "Keep", StringComparison.Ordinal);
        Assert.DoesNotContain((await client.UpdateDocumentAsync(new(In("Core/Store.cs"), renamed, 2))).Diagnostics, diagnostic => diagnostic.Severity == "Error");
        var broken = await SettledAsync(client, result => result.Errors.Count > 0);
        Assert.Equal(["Closed.cs", "Use.cs"], Files(broken));
        Assert.Equal(2, broken.Total);
        var use = broken.Errors[1];
        Assert.Equal(("CS1061", "Error", "Desk", 4), (use.Id, use.Severity, use.ProjectName, use.Line));
        Assert.Equal(In("Desk/Use.cs").Replace('/', '\\'), use.Path, ignoreCase: true);
        Assert.Equal(In("Desk/Desk.csproj").Replace('/', '\\'), use.ProjectPath, ignoreCase: true);
        Assert.Equal((await File.ReadAllTextAsync(In("Desk/Use.cs"))).IndexOf("Save", StringComparison.Ordinal), use.Start);
        Assert.True(Volatile.Read(ref announced) > 0);

        // Closing the file without saving gives the callers the method back.
        await client.CloseDocumentAsync(In("Core/Store.cs"));
        Assert.Empty((await SettledAsync(client, result => result.Errors.Count == 0)).Errors);
    }

    [Fact]
    public async Task OnlyAnEditDependentProjectsCanSeeChecksThemAgain()
    {
        await using var client = new WorkspaceClient();
        await client.LoadAsync(new(Solution));
        var renamed = Store.Replace("Save", "Keep", StringComparison.Ordinal);
        await client.UpdateDocumentAsync(new(In("Core/Store.cs"), renamed, 1));
        await SettledAsync(client, result => result.Errors.Count == 2);

        long version = 1;
        var body = renamed.Replace("{ }", "{ int count = \"text\"; }", StringComparison.Ordinal);
        Assert.Equal(1, await DueAfterAsync(body));
        // The dependent project's error is known from before and stays listed beside the new one.
        Assert.Equal(["Closed.cs", "Store.cs", "Use.cs"], Files(await SettledAsync(client, result => result.Errors.Count == 3)));
        Assert.Equal(1, await DueAfterAsync(renamed.Replace("    public", "    private int _count;\n    public", StringComparison.Ordinal)));
        Assert.Equal(2, await DueAfterAsync(renamed.Replace("    public", "    public int Count => 0;\n    public", StringComparison.Ordinal)));

        // How many projects an edit leaves to check. Checking starts 1.5 seconds after it at the earliest, so an answer that took
        // longer may have missed some; then the edit is taken back and made again. Not analyzed, which would check its project too.
        async Task<int> DueAfterAsync(string text)
        {
            while (true)
            {
                await SettledAsync(client, _ => true);
                var sent = Stopwatch.StartNew();
                await client.UpdateDocumentAsync(new(In("Core/Store.cs"), text, ++version, Analyze: false));
                int due = (await client.GetProjectErrorsAsync()).PendingProjects;
                if (sent.Elapsed < TimeSpan.FromSeconds(1)) return due;
                await client.UpdateDocumentAsync(new(In("Core/Store.cs"), renamed, ++version, Analyze: false));
            }
        }
    }

    [Fact]
    public async Task RenamingAXamlFieldReportsItsClosedCodeBehindButAnUnfinishedPageReportsNothing()
    {
        await using var client = new WorkspaceClient();
        await client.LoadAsync(new(Solution));
        // Half-typed markup declares no fields for the moment. The code-behind is not wrong because of that.
        await client.UpdateDocumentAsync(new(In("Desk/MainWindow.xaml"), Window.Replace("/>", "Content=\"", StringComparison.Ordinal), 1));
        await client.UpdateDocumentAsync(new(In("Core/Store.cs"), Store.Replace("Save", "Keep", StringComparison.Ordinal), 1));
        Assert.Equal(["Closed.cs", "Use.cs"], Files(await SettledAsync(client, result => result.Errors.Count > 0)));

        await client.UpdateDocumentAsync(new(In("Desk/MainWindow.xaml"), Window.Replace("SaveButton", "KeepButton", StringComparison.Ordinal), 2));
        var renamed = await SettledAsync(client, result => result.Errors.Count > 2);
        Assert.Equal(["Closed.cs", "MainWindow.xaml.cs", "Use.cs"], Files(renamed));
        Assert.Contains("SaveButton", renamed.Errors[1].Message);

        await client.UpdateDocumentAsync(new(In("Desk/MainWindow.xaml"), Window, 3));
        Assert.Equal(["Closed.cs", "Use.cs"], Files(await SettledAsync(client, result => result.Errors.Count == 2)));
    }

    [Fact]
    public async Task AFileChangedOnDiskIsCheckedAndARefreshedModelKeepsWhatWasKnown()
    {
        await using var client = new WorkspaceClient();
        await client.LoadAsync(new(Solution));
        await WriteAsync("Core/Store.cs", Store.Replace("Save", "Keep", StringComparison.Ordinal));
        Assert.True((await client.RefreshDiskDocumentsAsync(new([In("Core/Store.cs")]))).Changed);
        var known = await SettledAsync(client, result => result.Errors.Count > 0);
        Assert.Equal(["Closed.cs", "Use.cs"], Files(known));

        // A build refreshes the project model. What was known stays listed, whether or not it has been checked again by now.
        await client.RefreshAsync(new(Solution));
        Assert.Equal(known.Errors, (await client.GetProjectErrorsAsync()).Errors);
        Assert.Equal(known.Errors, (await SettledAsync(client, _ => true)).Errors);

        // Only the refreshed model says that the file is as it was, so the errors go because both projects are checked again.
        await WriteAsync("Core/Store.cs", Store);
        await client.RefreshAsync(new(Solution));
        await SettledAsync(client, result => result.Errors.Count == 0);
    }
}
