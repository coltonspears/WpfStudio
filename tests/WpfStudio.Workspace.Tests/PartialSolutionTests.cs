using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Loading and building some of a solution's projects. The fixture's third project cannot be evaluated at all, so a load or
/// build that so much as touches it says so.
/// </summary>
[Collection(WorkspaceCacheIsolationTests.Collection)]
public sealed class PartialSolutionTests : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-PartialSolution-").FullName;
    private readonly string? _previousCache = Environment.GetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE");
    // Named after its folder, so the filters written for it in the shared temporary folder are told apart from another test's.
    private string Solution => Path.Combine(_root, Path.GetFileName(_root) + ".sln");
    private string App => Path.Combine(_root, "App", "App.csproj");
    private string Library => Path.Combine(_root, "Library", "Library.csproj");
    private string Broken => Path.Combine(_root, "Broken", "Broken.csproj");

    public PartialSolutionTests() => Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", Path.Combine(_root, "cache"));

    public async Task InitializeAsync()
    {
        foreach (var project in new[] { App, Library, Broken }) Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        await File.WriteAllTextAsync(Library, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(_root, "Library", "Catalog.cs"), "namespace Library;\npublic class Catalog { public int Count() => 1; }\n");
        await File.WriteAllTextAsync(App, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"..\\Library\\Library.csproj\" /></ItemGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(_root, "App", "Program.cs"), "System.Console.WriteLine(new Library.Catalog().Count());\n");
        await File.WriteAllTextAsync(Broken, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><Import Project=\"not-there.targets\" /></Project>");
        await File.WriteAllTextAsync(Solution, string.Join("\r\n", [
            "Microsoft Visual Studio Solution File, Format Version 12.00",
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"App\\App.csproj\", \"{11111111-1111-1111-1111-111111111111}\"", "EndProject",
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Library\", \"Library\\Library.csproj\", \"{22222222-2222-2222-2222-222222222222}\"", "EndProject",
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Broken\", \"Broken\\Broken.csproj\", \"{33333333-3333-3333-3333-333333333333}\"", "EndProject",
            "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"Shared\", \"Shared\", \"{44444444-4444-4444-4444-444444444444}\"", "EndProject",
            // MSBuild builds only the projects a solution configuration maps, as Visual Studio writes them.
            "Global", "GlobalSection(SolutionConfigurationPlatforms) = preSolution", "Debug|Any CPU = Debug|Any CPU", "EndGlobalSection",
            "GlobalSection(ProjectConfigurationPlatforms) = postSolution",
            .. new[] { "1111", "2222", "3333" }.SelectMany(id => new[] { $"{{{id}{id}-{id}-{id}-{id}-{id}{id}{id}}}.Debug|Any CPU.ActiveCfg = Debug|Any CPU", $"{{{id}{id}-{id}-{id}-{id}-{id}{id}{id}}}.Debug|Any CPU.Build.0 = Debug|Any CPU" }),
            "EndGlobalSection",
            "GlobalSection(NestedProjects) = preSolution", "{22222222-2222-2222-2222-222222222222} = {44444444-4444-4444-4444-444444444444}", "EndGlobalSection",
            "EndGlobal", ""]));
        var restore = await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(Path.GetDirectoryName(App)!, "restore", App), CancellationToken.None);
        Assert.True(restore.ExitCode == 0, restore.Output + restore.Error);
    }

    public Task DisposeAsync()
    {
        Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", _previousCache);
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public void LeavingReferencedProjectsAloneIsSaidInEachCommandsOwnWay()
    {
        string[] Arguments(BuildOperation operation) => [.. BuildService.CreateArguments(new BuildRequest("App.csproj", operation, NoDependencies: true))];
        Assert.Contains("--no-dependencies", Arguments(BuildOperation.Build));
        Assert.Contains("--no-dependencies", Arguments(BuildOperation.Rebuild));
        Assert.Contains("-t:Rebuild", Arguments(BuildOperation.Rebuild));
        Assert.Contains("--no-dependencies", Arguments(BuildOperation.Restore));
        // `dotnet clean` rejects the switch, and `dotnet run` builds the references regardless of it.
        Assert.Contains("-p:BuildProjectReferences=false", Arguments(BuildOperation.Clean));
        Assert.DoesNotContain("--no-dependencies", Arguments(BuildOperation.Clean));
        Assert.DoesNotContain("--no-dependencies", Arguments(BuildOperation.Run));
        // Before the "--" that hands the rest to the program.
        var run = BuildService.CreateArguments(new BuildRequest("App.csproj", BuildOperation.Run, Arguments: "--verbose", NoDependencies: true)).ToList();
        Assert.InRange(run.IndexOf("-property:BuildProjectReferences=false"), 0, run.IndexOf("--") - 1);
        Assert.DoesNotContain(Arguments(BuildOperation.Test), argument => argument.Contains("ependencies", StringComparison.Ordinal) || argument.Contains("BuildProjectReferences", StringComparison.Ordinal));

        foreach (var operation in new[] { BuildOperation.Build, BuildOperation.Rebuild, BuildOperation.Clean, BuildOperation.Restore, BuildOperation.Run, BuildOperation.Test })
            Assert.DoesNotContain(BuildService.CreateArguments(new BuildRequest("App.csproj", operation)),
                argument => argument.Contains("ependencies", StringComparison.Ordinal) || argument.Contains("BuildProjectReferences", StringComparison.Ordinal));
    }

    [Fact]
    public void VisualStudioMSBuildLeavesReferencedProjectsAloneByProperty()
    {
        string[] Arguments(BuildOperation operation, bool alone = true) => [.. BuildService.CreateFrameworkMSBuildArguments(new BuildRequest("App.csproj", operation, NoDependencies: alone))];
        foreach (var operation in new[] { BuildOperation.Build, BuildOperation.Rebuild, BuildOperation.Clean })
        {
            Assert.Contains("-p:BuildProjectReferences=false", Arguments(operation));
            Assert.DoesNotContain("-p:BuildProjectReferences=false", Arguments(operation, alone: false));
        }
        // Restore follows project references by a property of its own.
        Assert.Contains("-p:RestoreRecursive=false", Arguments(BuildOperation.Restore));
        Assert.DoesNotContain("-p:BuildProjectReferences=false", Arguments(BuildOperation.Restore));
        Assert.DoesNotContain("-p:RestoreRecursive=false", Arguments(BuildOperation.Restore, alone: false));
        // MSBuild's own command line has no "--no-dependencies".
        Assert.DoesNotContain("--no-dependencies", Arguments(BuildOperation.Build));
    }

    [Fact]
    public void EachChoiceOfProjectsHasASavedModelOfItsOwn()
    {
        string Saved(params string[] projects) => SolutionCache.FileFor(new LoadWorkspaceRequest(Solution, Projects: projects));
        var whole = SolutionCache.FileFor(new LoadWorkspaceRequest(Solution));

        Assert.NotEqual(whole, Saved(App));
        Assert.NotEqual(Saved(App), Saved(Library));
        Assert.NotEqual(Saved(App), Saved(App, Library));
        // The same choice, however it is ordered or cased, and a list with nothing in it chooses nothing.
        Assert.Equal(Saved(App, Library), Saved(Library.ToUpperInvariant(), App, App));
        Assert.Equal(whole, Saved());
        Assert.NotEqual(Saved(App), SolutionCache.FileFor(new LoadWorkspaceRequest(Solution, "Release", Projects: [App])));
    }

    [Fact]
    public async Task ALoadOfChosenProjectsLeavesTheRestOfTheSolutionUntouched()
    {
        // The control: anything that evaluates the third project fails on it.
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProjectDiscovery.EvaluateAsync(Broken, "Debug", null, CancellationToken.None));
        var chosen = new LoadWorkspaceRequest(Solution, UseCache: true, Projects: [App]);

        await using (var first = new WorkspaceClient())
        {
            var loaded = await first.LoadAsync(chosen);
            Assert.False(loaded.Cached);
            AssertAppAndLibraryOnly(loaded);
            // The referenced project is loaded as source, not as a compiled reference.
            Assert.Contains(await first.SearchSymbolsAsync(new("Catalog")), symbol => symbol.Name == "Catalog");

            var refreshed = await first.RefreshAsync(chosen with { UseCache = false });
            AssertAppAndLibraryOnly(refreshed);
            await WaitForSavedModelAsync(chosen);
        }

        await using var client = new WorkspaceClient();
        // Another choice of projects does not start from the model saved for this one.
        var other = await client.LoadAsync(chosen with { Projects = [Library] });
        Assert.False(other.Cached);
        Assert.Equal([Library], other.Projects.Select(project => project.ProjectPath));
        Assert.Equal([App, Library, Broken], other.SolutionProjects);

        var cached = await client.LoadAsync(chosen);
        Assert.True(cached.Cached);
        AssertAppAndLibraryOnly(cached);
    }

    private void AssertAppAndLibraryOnly(WorkspaceSnapshot snapshot)
    {
        var issues = string.Join(" | ", snapshot.Issues.Select(issue => issue.Message));
        Assert.Equal(Solution, snapshot.Path);
        Assert.Equal(Solution, snapshot.SolutionPath);
        // The chosen project and the one it references; the solution's whole list still names the one left out.
        Assert.Equal([App, Library], snapshot.Projects.Select(project => project.ProjectPath).Order(StringComparer.Ordinal));
        Assert.Equal([App, Library, Broken], snapshot.SolutionProjects);
        Assert.Equal([new(Library, "Shared")], snapshot.SolutionFolders!);
        Assert.All(snapshot.Projects, project => Assert.Contains(project.Files, file => file.Kind == "Compile"));
        Assert.DoesNotContain("Broken", issues, StringComparison.Ordinal);
        Assert.DoesNotContain(snapshot.Issues, issue => issue.Severity == "Error");
    }

    [Fact]
    public async Task ASolutionFilterFileOpensWithTheProjectsItLists()
    {
        var filter = Path.Combine(_root, "filters", "Library only.slnf");
        Directory.CreateDirectory(Path.GetDirectoryName(filter)!);
        await File.WriteAllTextAsync(filter, """{ "solution": { "path": "..\\Shop.sln", "projects": [ "Library\\Library.csproj", "Gone\\Gone.csproj" ] } }""".Replace("Shop.sln", Path.GetFileName(Solution)));

        await using var client = new WorkspaceClient();
        var snapshot = await client.LoadAsync(new LoadWorkspaceRequest(filter));

        Assert.Equal(filter, snapshot.Path);
        Assert.Equal(Solution, snapshot.SolutionPath);
        Assert.Equal([Library], snapshot.Projects.Select(project => project.ProjectPath));
        Assert.Equal([App, Library, Broken], snapshot.SolutionProjects);
        Assert.Contains(snapshot.Issues, issue => issue.Severity == "Warning" && issue.Message.Contains("Gone.csproj", StringComparison.Ordinal));
        Assert.DoesNotContain(snapshot.Issues, issue => issue.Message.Contains("Broken", StringComparison.Ordinal) || issue.Severity == "Error");
        Assert.Contains("Debug", snapshot.Configurations!);

        // A personal choice on top of the file adds a project the file leaves out.
        var widened = await client.LoadAsync(new LoadWorkspaceRequest(filter, Projects: [App]));
        Assert.Equal([App, Library], widened.Projects.Select(project => project.ProjectPath).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(widened.Issues, issue => issue.Message.Contains("Broken", StringComparison.Ordinal) || issue.Severity == "Error");
    }

    [Fact]
    public async Task ABuildOfChosenProjectsLeavesTheRestAloneAndAProjectOnlyBuildNeedsItsReferencesBuiltOnce()
    {
        var build = new BuildService();
        var output = new List<string>();
        var progress = new SynchronousProgress(output);

        // Nothing is built yet: running the last build says so instead of failing inside `dotnet run`.
        var nothing = await Assert.ThrowsAsync<FileNotFoundException>(() => build.RunAsync(new BuildRequest(App, BuildOperation.Run, NoBuild: true)));
        Assert.StartsWith("App has no Debug build to run", nothing.Message);
        Assert.Contains("Build the project first", nothing.Message);

        // The project alone cannot compile against a reference that was never built.
        var alone = await build.RunAsync(new BuildRequest(App, NoDependencies: true), progress);
        Assert.NotEqual(0, alone.ExitCode);
        Assert.Contains(alone.Diagnostics, diagnostic => diagnostic.Id == "CS0006");
        Assert.False(File.Exists(Path.Combine(_root, "Library", "bin", "Debug", "net10.0", "Library.dll")));

        // The whole solution cannot build; the chosen project and what it references can.
        output.Clear();
        var part = await build.RunAsync(new BuildRequest(Solution, Projects: [App]), progress);
        Assert.True(part.ExitCode == 0, string.Join(Environment.NewLine, output));
        Assert.True(File.Exists(Path.Combine(_root, "App", "bin", "Debug", "net10.0", "App.dll")));
        Assert.True(File.Exists(Path.Combine(_root, "Library", "bin", "Debug", "net10.0", "Library.dll")));
        Assert.False(Directory.Exists(Path.Combine(_root, "Broken", "bin")));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(Path.GetTempPath(), "WpfStudio", "SolutionFilters"), Path.GetFileNameWithoutExtension(Solution) + ".*.slnf"));

        // With its references built once, the project builds alone, and the last build runs without building.
        output.Clear();
        var again = await build.RunAsync(new BuildRequest(App, BuildOperation.Rebuild, NoDependencies: true), progress);
        Assert.True(again.ExitCode == 0, string.Join(Environment.NewLine, output));
        output.Clear();
        var run = await build.RunAsync(new BuildRequest(App, BuildOperation.Run, NoBuild: true), progress);
        Assert.True(run.ExitCode == 0, string.Join(Environment.NewLine, output));
        Assert.Contains("1", output);
    }

    private sealed class SynchronousProgress(List<string> lines) : IProgress<BuildOutputEvent>
    {
        public void Report(BuildOutputEvent value) { lock (lines) lines.Add(value.Text); }
    }

    // The worker saves the model after answering the load, so it must stay alive until the file appears.
    private static async Task WaitForSavedModelAsync(LoadWorkspaceRequest request)
    {
        var saved = SolutionCache.FileFor(request);
        for (var attempt = 0; attempt < 600 && !File.Exists(saved); attempt++) await Task.Delay(100);
        Assert.True(File.Exists(saved), "The worker did not save the project model.");
    }
}
