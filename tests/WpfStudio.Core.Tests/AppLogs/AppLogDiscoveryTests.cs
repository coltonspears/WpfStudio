using WpfStudio.Core.AppLogs;

namespace WpfStudio.Core.Tests.AppLogs;

/// <summary>Finding an app's logs in a temporary project tree: build output, logs folders, Serilog and NLog settings, app data folders and rolling sets.</summary>
public sealed class AppLogDiscoveryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wpfstudio-applog-find-").FullName;
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string File(string relative, string text = "2024-05-01 12:00:00.000 +00:00 [INF] Hello\n2024-05-01 12:00:01.000 +00:00 [INF] Again\n", TimeSpan? age = null)
    {
        string path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        System.IO.File.SetLastWriteTimeUtc(path, (_now - (age ?? TimeSpan.Zero)).UtcDateTime);
        return path;
    }

    private AppLogProjectInfo Project(string? output = null) => new(Path.Combine(_root, "Shop", "Shop.csproj"), "Shop", output, "Debug",
        Path.Combine(_root, "local"), Path.Combine(_root, "roaming"));

    [Fact]
    public void FindsLogsInTheOutputItsLogsFoldersSettingsAndAppDataAndGroupsRollingSets()
    {
        File("Shop/Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Product>Shop Deluxe</Product><Company>Acme</Company></PropertyGroup></Project>");
        string output = Path.Combine(_root, "Shop", "bin", "Debug", "net10.0-windows");
        // The output's own files: a log, and files that are not logs at all.
        File("Shop/bin/Debug/net10.0-windows/startup.log", age: TimeSpan.FromHours(3));
        File("Shop/bin/Debug/net10.0-windows/Shop.deps.json", "{\"runtimeTarget\":{}}");
        File("Shop/bin/Debug/net10.0-windows/notes.txt", "just some notes\nnothing more\n");
        // A rolling set in logs: three days, one of them split by size.
        File("Shop/bin/Debug/net10.0-windows/logs/app-20241216.log", age: TimeSpan.FromDays(2));
        File("Shop/bin/Debug/net10.0-windows/logs/app-20241217.log", age: TimeSpan.FromDays(1));
        File("Shop/bin/Debug/net10.0-windows/logs/app-20241218_001.log", age: TimeSpan.FromMinutes(1));
        // NLog's numbered archives.
        File("Shop/bin/Debug/net10.0-windows/logs/trace.log");
        File("Shop/bin/Debug/net10.0-windows/logs/trace.log.1", age: TimeSpan.FromHours(1));
        // Serilog's File sink, wrapped by Async, writing compact JSON into a folder of its own.
        File("Shop/appsettings.json", """
            { // comments are allowed
              "Serilog": { "WriteTo": [ { "Name": "Console" }, { "Name": "Async", "Args": { "configure": [ { "Name": "File", "Args": { "path": "diagnostics/shop-.clef", "rollingInterval": "Day" } } ] } } ] }
            }
            """);
        File("Shop/bin/Debug/net10.0-windows/diagnostics/shop-20241218.clef", "{\"@t\":\"2024-05-01T10:00:00Z\",\"@mt\":\"Hi\"}\n");
        // NLog writing to the app data folder.
        File("Shop/NLog.config", """
            <?xml version="1.0" encoding="utf-8" ?>
            <nlog xmlns="http://www.nlog-project.org/schemas/NLog.xsd" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <targets><target xsi:type="File" name="f" fileName="${specialfolder:folder=LocalApplicationData}/Acme/nlog/${shortdate}.txt" /></targets>
            </nlog>
            """);
        File("local/Acme/nlog/2024-12-18.txt", "2024-12-18 10:00:00.0000|INFO|Shop|Hi\n2024-12-18 10:00:01.0000|WARN|Shop|Careful\n");
        // A folder named after the product, under %APPDATA%.
        File("roaming/Shop Deluxe/errors.log", age: TimeSpan.FromDays(10));

        var found = AppLogDiscovery.Find(Project(output), runStarted: _now - TimeSpan.FromMinutes(30));
        var byName = found.Sets.ToDictionary(set => set.Name);

        Assert.Equal(new HashSet<string> { "app-*.log", "*.txt", "shop-*.clef", "trace.log", "startup.log", "errors.log" }, found.Sets.Select(set => set.Name).ToHashSet());
        Assert.Equal(6, found.Sets.Count);
        Assert.DoesNotContain(found.Sets, set => set.Name is "Shop.deps.json" or "notes.txt");

        var rolling = byName["app-*.log"];
        Assert.Equal(["app-20241218_001.log", "app-20241217.log", "app-20241216.log"], rolling.Files.Select(file => Path.GetFileName(file.Path)));
        Assert.True(rolling.IsRolling);
        Assert.Equal("logs folder", rolling.Origin);
        Assert.Equal(["trace.log", "trace.log.1"], byName["trace.log"].Files.Select(file => Path.GetFileName(file.Path)));
        Assert.Equal("Serilog in appsettings.json", byName["shop-*.clef"].Origin);
        Assert.Equal("NLog.config", byName["*.txt"].Origin);
        Assert.Equal(["2024-12-18.txt"], byName["*.txt"].Files.Select(file => Path.GetFileName(file.Path)));
        Assert.Equal("%APPDATA%", byName["errors.log"].Origin);
        Assert.Equal("build output", byName["startup.log"].Origin);
        Assert.True(byName["startup.log"].Newest.Size > 0);

        // Written since the run started first, then the most recent.
        var recent = found.Sets.TakeWhile(set => set.Newest.LastWrite >= _now - TimeSpan.FromMinutes(30)).Select(set => set.Name).ToHashSet();
        Assert.Equal(new HashSet<string> { "app-*.log", "trace.log", "shop-*.clef", "*.txt" }, recent);
        Assert.Equal(["startup.log", "errors.log"], found.Sets.Skip(4).Select(set => set.Name));
        Assert.False(found.Truncated);
    }

    [Fact]
    public void WithoutAnOutputFolderItSearchesBinOfTheConfiguration()
    {
        File("Shop/Shop.csproj", "<Project />");
        File("Shop/bin/Debug/net8.0/logs/app.log");
        File("Shop/bin/Release/net8.0/logs/release.log");
        var found = AppLogDiscovery.Find(Project());
        Assert.Equal(["app.log"], found.Sets.Select(set => set.Name));
    }

    [Fact]
    public void AClassicBuildAndAnOutputFolderNotBuiltYetStillLeadToTheLogs()
    {
        File("Shop/Shop.csproj", "<Project />");
        File("Shop/bin/Debug/Shop.exe", "MZ");
        File("Shop/bin/Debug/appsettings.json", "{\"Serilog\":{\"WriteTo\":[{\"Name\":\"File\",\"Args\":{\"path\":\"diagnostics/shop.log\"}}]}}");
        File("Shop/bin/Debug/diagnostics/shop.log");
        File("Shop/bin/Debug/logs/app.log");
        var found = AppLogDiscovery.Find(Project() with { OutputFolder = Path.Combine(_root, "Shop", "bin", "x64", "Debug") });
        Assert.Equal(["app.log", "shop.log"], found.Sets.Select(set => set.Name).Order(StringComparer.Ordinal));
        Assert.Contains(found.Sets, set => set.Name == "shop.log" && set.Origin == "Serilog in appsettings.json");
    }

    [Fact]
    public void LinksAndSettingsThatNameFilesOtherThanLogsAreLeftOut()
    {
        File("Shop/Shop.csproj", "<Project />");
        string output = Path.Combine(_root, "Shop", "bin", "Debug", "net8.0");
        File("Shop/bin/Debug/net8.0/logs/app.log");
        string settings = File("elsewhere/settings.json", "{ \"Theme\": \"Dark\" }");
        string notes = File("elsewhere/notes", "A file that is no log\n");
        string other = File("elsewhere/other.log");
        // The settings are the project's text: a path there that names a file that is no log is not taken.
        File("Shop/appsettings.json", "{\"Serilog\":{\"WriteTo\":[{\"Name\":\"File\",\"Args\":{\"path\":" + System.Text.Json.JsonSerializer.Serialize(settings)
            + "}},{\"Name\":\"File\",\"Args\":{\"path\":" + System.Text.Json.JsonSerializer.Serialize(notes) + "}}]}}");
        // A linked file or folder among the logs can lead anywhere, so the search leaves it out.
        TryLink(Path.Combine(output, "logs", "linked.log"), other, directory: false);
        TryLink(Path.Combine(output, "logs", "more"), Path.Combine(_root, "elsewhere"), directory: true);

        var found = AppLogDiscovery.Find(Project(output));
        Assert.Equal(["app.log"], found.Sets.Select(set => set.Name));
    }

    /// <summary>A link, where this process may make one; Windows lets only an elevated process or Developer Mode do so.</summary>
    private static void TryLink(string link, string target, bool directory)
    {
        try
        {
            if (directory) Directory.CreateSymbolicLink(link, target);
            else System.IO.File.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException) { }
    }

    [Fact]
    public void TheSearchIsBoundedInDepth()
    {
        File("Shop/Shop.csproj", "<Project />");
        File("Shop/bin/Debug/net8.0/logs/a/b/c/shallow.log");
        File("Shop/bin/Debug/net8.0/logs/a/b/c/d/deep.log");
        var found = AppLogDiscovery.Find(Project());
        Assert.Equal(["shallow.log"], found.Sets.Select(set => set.Name));
    }

    [Theory]
    [InlineData("app-20241218.log", "app-*.log")]
    [InlineData("app20241218_003.txt", "app*.txt")]
    [InlineData("app.log.12", "app.log")]
    [InlineData("app_001.log", "app_*.log")]
    [InlineData("2024-12-18.log", "*.log")]
    [InlineData("app.log", "app.log")]
    [InlineData("shop-v2.log", "shop-v2.log")]
    public void RollingNamesShareAKey(string name, string key) => Assert.Equal(key, AppLogDiscovery.SetKey(name));
}
