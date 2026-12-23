using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

[Collection(WorkspaceCacheIsolationTests.Collection)]
public sealed class SolutionCacheTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-SolutionCache-").FullName;
    private readonly string? _previousCache = Environment.GetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE");

    public SolutionCacheTests() => Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", Path.Combine(_root, "cache"));

    [Fact]
    public async Task ASavedModelStartsLanguageServicesAndARefreshReplacesItWithoutLosingUnsavedText()
    {
        var project = Path.Combine(_root, "Shop", "Shop.csproj");
        var source = Path.Combine(_root, "Shop", "OrderStore.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup></Project>");
        await File.WriteAllTextAsync(source, "namespace Shop;\npublic interface IStore { void Save(); }\npublic sealed class OrderStore : IStore { public void Save() { } }\n");
        var restore = await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(Path.GetDirectoryName(project)!, "restore", project), CancellationToken.None);
        Assert.True(restore.ExitCode == 0, restore.Output + restore.Error);

        await using (var first = new WorkspaceClient())
        {
            var full = await first.LoadAsync(new LoadWorkspaceRequest(project, UseCache: true));
            Assert.False(full.Cached);
            await WaitForSavedModelAsync(project);
        }
        Assert.Null(await SolutionCache.ReadAsync(new LoadWorkspaceRequest(project), "0.0.0", CancellationToken.None));

        await using var client = new WorkspaceClient();
        var cached = await client.LoadAsync(new LoadWorkspaceRequest(project, UseCache: true));
        Assert.True(cached.Cached);
        Assert.DoesNotContain(cached.Issues, issue => issue.Message.Contains("out of date", StringComparison.Ordinal));
        Assert.Contains(Assert.Single(cached.Projects).Files, file => file.Path == source);
        var text = await File.ReadAllTextAsync(source) + "public sealed class Unsaved : IStore { public void Save() { } }\n";
        await client.UpdateDocumentAsync(new(source, text, 1, Analyze: false));
        Assert.Contains(await client.SearchSymbolsAsync(new("OrderSto")), symbol => symbol.Name == "OrderStore");

        var refreshed = await client.RefreshAsync(new LoadWorkspaceRequest(project));
        Assert.False(refreshed.Cached);
        // The open buffer is replayed into the MSBuild-loaded solution.
        var implementations = await client.FindImplementationsAsync(new(source, text.IndexOf("void Save", StringComparison.Ordinal) + 6, 1));
        Assert.Equal(2, implementations.Count);
    }

    [Fact]
    public async Task RequestsAreAnsweredWhileARefreshReplacesTheModel()
    {
        var project = Path.Combine(_root, "Shop", "Shop.csproj");
        var source = Path.Combine(_root, "Shop", "Order.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        const string text = "namespace Shop;\npublic sealed class Order\n{\n    public int Total { get; set; }\n    public int Twice() => this.Total * 2;\n}\n";
        await File.WriteAllTextAsync(source, text);
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(Path.GetDirectoryName(project)!, "restore", project), CancellationToken.None)).ExitCode);
        await using var client = new WorkspaceClient();
        await client.LoadAsync(new LoadWorkspaceRequest(project));
        int member = text.IndexOf("this.", StringComparison.Ordinal) + "this.".Length;
        int answered = 0;
        using var ended = new CancellationTokenSource();
        Assert.True((await client.UpdateDocumentAsync(new(source, text, 1, Analyze: false))).Accepted);
        async Task AskAsync(Func<Task> ask)
        {
            while (!ended.IsCancellationRequested)
            {
                await ask();
                Interlocked.Increment(ref answered);
            }
        }
        // A list asked for before the swap came back empty, and a request after it was refused as stale until the text was replayed.
        // Only one asks for lists, because the worker answers the newest such request alone.
        Task[] asking =
        [
            Task.Run(() => AskAsync(async () => Assert.Contains((await client.GetCompletionsAsync(new(source, member, 1))).Items, item => item.DisplayText == "Total"))),
            Task.Run(() => AskAsync(async () => Assert.NotNull(await client.GetQuickInfoAsync(new(source, member, 1)))))
        ];
        for (int refresh = 0; refresh < 5; refresh++) await client.RefreshAsync(new LoadWorkspaceRequest(project));
        await ended.CancelAsync();
        await Task.WhenAll(asking);
        Assert.True(answered > 5, $"Only {answered} rounds ran beside the refreshes.");
    }

    [Fact]
    public async Task AnOutOfDateSavedModelStillStartsAndTheRefreshCorrectsIt()
    {
        var project = Path.Combine(_root, "Lib", "Lib.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(_root, "Lib", "Value.cs"), "namespace Lib; public sealed class Value { }");
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(Path.GetDirectoryName(project)!, "restore", project), CancellationToken.None)).ExitCode);
        await using (var first = new WorkspaceClient())
        {
            await first.LoadAsync(new LoadWorkspaceRequest(project));
            await WaitForSavedModelAsync(project);
        }

        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><RootNamespace>Changed</RootNamespace></PropertyGroup></Project>");
        var added = Path.Combine(_root, "Lib", "Added.cs");
        await File.WriteAllTextAsync(added, "namespace Lib; public sealed class Added { }");
        await using var client = new WorkspaceClient();
        var stale = await client.LoadAsync(new LoadWorkspaceRequest(project, UseCache: true));
        Assert.True(stale.Cached);
        Assert.Contains(stale.Issues, issue => issue.Message.Contains("out of date", StringComparison.Ordinal));
        Assert.DoesNotContain(Assert.Single(stale.Projects).Files, file => file.Path == added);
        Assert.Contains(await client.SearchSymbolsAsync(new("Value")), symbol => symbol.Name == "Value");

        var refreshed = await client.RefreshAsync(new LoadWorkspaceRequest(project));
        Assert.False(refreshed.Cached);
        Assert.Contains(Assert.Single(refreshed.Projects).Files, file => file.Path == added);
        Assert.Contains(await client.SearchSymbolsAsync(new("Added")), symbol => symbol.Name == "Added");
    }

    [Fact]
    public async Task AProjectMSBuildCannotOpenDoesNotTakeItsAnswersAwayFromTheSavedModel()
    {
        var solution = Path.Combine(_root, "Shop.slnx");
        var broken = Path.Combine(_root, "Broken", "Broken.csproj");
        var healthy = Path.Combine(_root, "Healthy", "Healthy.csproj");
        foreach (var project in new[] { broken, healthy })
        {
            var name = Path.GetFileNameWithoutExtension(project);
            Directory.CreateDirectory(Path.GetDirectoryName(project)!);
            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(_root, name, name + "Type.cs"), $"namespace {name}; public sealed class {name}Type {{ }}");
            Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(_root, "restore", project), CancellationToken.None)).ExitCode);
        }
        await File.WriteAllTextAsync(solution, "<Solution><Project Path=\"Broken/Broken.csproj\" /><Project Path=\"Healthy/Healthy.csproj\" /></Solution>");
        await using (var first = new WorkspaceClient())
        {
            await first.LoadAsync(new LoadWorkspaceRequest(solution));
            await WaitForSavedModelAsync(solution);
        }

        await File.WriteAllTextAsync(broken, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>");
        await using var client = new WorkspaceClient();
        Assert.True((await client.LoadAsync(new LoadWorkspaceRequest(solution, UseCache: true))).Cached);
        await Assert.ThrowsAnyAsync<Exception>(() => client.RefreshAsync(new LoadWorkspaceRequest(solution)));

        Assert.Contains(await client.SearchSymbolsAsync(new("BrokenType")), symbol => symbol.Name == "BrokenType");
        Assert.Contains(await client.SearchSymbolsAsync(new("HealthyType")), symbol => symbol.Name == "HealthyType");
    }

    [Fact]
    public async Task AProjectThatStoppedCompilingAnythingDoesNotHoldBackTheRefresh()
    {
        var solution = Path.Combine(_root, "Shop.slnx");
        var emptied = Path.Combine(_root, "Emptied", "Emptied.csproj");
        var other = Path.Combine(_root, "Other", "Other.csproj");
        foreach (var project in new[] { emptied, other })
        {
            var name = Path.GetFileNameWithoutExtension(project);
            Directory.CreateDirectory(Path.GetDirectoryName(project)!);
            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(_root, name, name + "Type.cs"), $"namespace {name}; public sealed class {name}Type {{ }}");
            Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(_root, "restore", project), CancellationToken.None)).ExitCode);
        }
        await File.WriteAllTextAsync(solution, "<Solution><Project Path=\"Emptied/Emptied.csproj\" /><Project Path=\"Other/Other.csproj\" /></Solution>");
        await using (var first = new WorkspaceClient())
        {
            await first.LoadAsync(new LoadWorkspaceRequest(solution));
            await WaitForSavedModelAsync(solution);
        }

        // Its source stays on disk, but the project no longer includes that or anything generated.
        await File.WriteAllTextAsync(emptied, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><GenerateAssemblyInfo>false</GenerateAssemblyInfo><GenerateTargetFrameworkAttribute>false</GenerateTargetFrameworkAttribute></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(_root, "Other", "AddedType.cs"), "namespace Other; public sealed class AddedType { }");
        await using var client = new WorkspaceClient();
        Assert.True((await client.LoadAsync(new LoadWorkspaceRequest(solution, UseCache: true))).Cached);
        await client.RefreshAsync(new LoadWorkspaceRequest(solution));

        Assert.Contains(await client.SearchSymbolsAsync(new("AddedType")), symbol => symbol.Name == "AddedType");
        Assert.DoesNotContain(await client.SearchSymbolsAsync(new("EmptiedType")), symbol => symbol.Name == "EmptiedType");
    }

    [Fact]
    public async Task ASolutionThatLostAndGainedProjectsStillStartsFromItsSavedModel()
    {
        var solution = Path.Combine(_root, "Shop.slnx");
        string Project(string name, string body = "") => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>{body}</Project>";
        async Task<string> WriteProjectAsync(string name, string body = "")
        {
            var path = Path.Combine(_root, name, name + ".csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, Project(name, body));
            await File.WriteAllTextAsync(Path.Combine(_root, name, name + "Type.cs"), $"namespace {name}; public sealed class {name}Type {{ }}");
            return path;
        }
        var kept = await WriteProjectAsync("Kept", "<ItemGroup><ProjectReference Include=\"..\\Gone\\Gone.csproj\" /></ItemGroup>");
        var gone = await WriteProjectAsync("Gone");
        await File.WriteAllTextAsync(solution, "<Solution><Project Path=\"Kept/Kept.csproj\" /><Project Path=\"Gone/Gone.csproj\" /></Solution>");
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(_root, "restore", kept), CancellationToken.None)).ExitCode);
        await using (var first = new WorkspaceClient())
        {
            await first.LoadAsync(new LoadWorkspaceRequest(solution));
            await WaitForSavedModelAsync(solution);
        }

        Directory.Delete(Path.GetDirectoryName(gone)!, true);
        await WriteProjectAsync("Kept");
        var added = await WriteProjectAsync("Added");
        await File.WriteAllTextAsync(solution, "<Solution><Project Path=\"Kept/Kept.csproj\" /><Project Path=\"Added/Added.csproj\" /></Solution>");
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(_root, "restore", added), CancellationToken.None)).ExitCode);
        await using var client = new WorkspaceClient();
        var stale = await client.LoadAsync(new LoadWorkspaceRequest(solution, UseCache: true));
        Assert.True(stale.Cached);
        Assert.Equal(["Added", "Kept"], stale.Projects.Select(project => project.Name).Order());
        Assert.Contains(await client.SearchSymbolsAsync(new("KeptType")), symbol => symbol.Name == "KeptType");

        var refreshed = await client.RefreshAsync(new LoadWorkspaceRequest(solution));
        Assert.Equal(["Added", "Kept"], refreshed.Projects.Select(project => project.Name).Order());
        Assert.Contains(await client.SearchSymbolsAsync(new("AddedType")), symbol => symbol.Name == "AddedType");
    }

    [Fact]
    public async Task AWorkspaceStartedFromItsSavedModelKeepsAReferenceOutsideTheSolutionAvailable()
    {
        var solution = Path.Combine(_root, "Shop.slnx");
        var app = Path.Combine(_root, "App", "App.csproj");
        var library = Path.Combine(_root, "Library", "Library.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(app)!);
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        await File.WriteAllTextAsync(app, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"..\\Library\\Library.csproj\" /></ItemGroup></Project>");
        await File.WriteAllTextAsync(library, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(_root, "Library", "Value.cs"), "namespace Library; public sealed class Value { }");
        await File.WriteAllTextAsync(solution, "<Solution><Project Path=\"App/App.csproj\" /></Solution>");
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(_root, "restore", app), CancellationToken.None)).ExitCode);
        await using (var first = new WorkspaceClient())
        {
            await first.LoadAsync(new LoadWorkspaceRequest(solution));
            await WaitForSavedModelAsync(solution);
        }

        await using var client = new WorkspaceClient();
        Assert.True((await client.LoadAsync(new LoadWorkspaceRequest(solution, UseCache: true))).Cached);

        var analysis = await client.AnalyzeXamlProjectAsync(new(1, []));
        Assert.True(analysis.Accepted, analysis.Status);
    }

    [Fact]
    public async Task VerifyingDocumentsNotYetLoadedOnAnUnchangedDiskChangesNothing()
    {
        var project = Path.Combine(_root, "Lib", "Lib.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(_root, "Lib", "Value.cs"), "namespace Lib; public sealed class Value { }");
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(_root, "restore", project), CancellationToken.None)).ExitCode);
        await using (var first = new WorkspaceClient())
        {
            await first.LoadAsync(new LoadWorkspaceRequest(project));
            await WaitForSavedModelAsync(project);
        }

        await using var client = new WorkspaceClient();
        Assert.True((await client.LoadAsync(new LoadWorkspaceRequest(project, UseCache: true))).Cached);

        // A cached start has compiled nothing, so no document's text is in memory yet.
        var refresh = await client.RefreshDiskDocumentsAsync(new());
        Assert.True(refresh.Accepted, refresh.Status);
        Assert.False(refresh.Changed);
    }

    [Fact]
    public async Task AModelNothingHasOvertakenNeedsNoRefreshAndAFileAddedSinceAsksForOne()
    {
        var project = Path.Combine(_root, "Lib", "Lib.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        var source = Path.Combine(_root, "Lib", "Value.cs");
        await File.WriteAllTextAsync(source, "namespace Lib; public sealed class Value { }");
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(_root, "restore", project), CancellationToken.None)).ExitCode);
        var request = new LoadWorkspaceRequest(project, UseCache: true);
        await using (var first = new WorkspaceClient())
        {
            Assert.False((await first.LoadAsync(request)).Verified);
            await WaitForSavedModelAsync(project);
        }

        // Another text in the same file is read by every start, and is no reason to ask MSBuild.
        await File.WriteAllTextAsync(source, "namespace Lib; public sealed class Value { } public sealed class Second { }");
        await using (var unchanged = new WorkspaceClient())
        {
            var current = await unchanged.LoadAsync(request);
            Assert.True(current is { Cached: true, Verified: true }, string.Join(" ", current.Issues.Select(issue => issue.Message)));
            Assert.Contains(await unchanged.SearchSymbolsAsync(new("Second")), symbol => symbol.Name == "Second");
        }
        var outline = SolutionOutline.Read(request, out bool saved);
        Assert.True(saved);
        Assert.Contains(Assert.Single(outline!.Projects).Files, file => file.Path == source);

        await File.WriteAllTextAsync(Path.Combine(_root, "Lib", "Added.cs"), "namespace Lib; public sealed class Added { }");
        await using var client = new WorkspaceClient();
        Assert.True(await client.LoadAsync(request) is { Cached: true, Verified: false });
    }

    [Fact]
    public async Task ASavedModelAnswersForFilesWithAndWithoutPagesFromTheFirstRequestOn()
    {
        var library = Path.Combine(_root, "Shop", "Shop.csproj");
        var app = Path.Combine(_root, "Till", "Till.csproj");
        var order = Path.Combine(_root, "Shop", "Order.cs");
        var codeBehind = Path.Combine(_root, "Till", "TillView.xaml.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        Directory.CreateDirectory(Path.GetDirectoryName(app)!);
        await File.WriteAllTextAsync(library, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(order, "namespace Shop;\npublic sealed class Order\n{\n    public int Total => missing;\n}\n");
        await File.WriteAllTextAsync(app, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF></PropertyGroup>"
            + "<ItemGroup><ProjectReference Include=\"..\\Shop\\Shop.csproj\" /></ItemGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(_root, "Till", "TillView.xaml"), "<UserControl x:Class=\"Till.TillView\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
            + "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><TextBox x:Name=\"Amount\" /></UserControl>");
        await File.WriteAllTextAsync(codeBehind, "namespace Till;\npublic partial class TillView : System.Windows.Controls.UserControl\n{\n    public string Read() => Amount.Text;\n    public int Bad() => Amount.Nothing;\n}\n");
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(Path.GetDirectoryName(app)!, "restore", app), CancellationToken.None)).ExitCode);
        await using (var first = new WorkspaceClient())
        {
            await first.LoadAsync(new LoadWorkspaceRequest(app, UseCache: true));
            await WaitForSavedModelAsync(app);
        }

        await using var client = new WorkspaceClient();
        Assert.True((await client.LoadAsync(new LoadWorkspaceRequest(app, UseCache: true))).Cached);
        // The library has nothing to do with the page and is not held up by it. The code-behind needs the field the page declares.
        var inLibrary = await client.UpdateDocumentAsync(new(order, await File.ReadAllTextAsync(order), 1));
        Assert.Equal("CS0103", Assert.Single(inLibrary.Diagnostics, diagnostic => diagnostic.Severity == "Error").Id);
        Assert.NotEmpty((await client.GetEditorDecorationsAsync(new(order, 1))).Spans);
        var inApp = await client.UpdateDocumentAsync(new(codeBehind, await File.ReadAllTextAsync(codeBehind), 1));
        Assert.Contains("Nothing", Assert.Single(inApp.Diagnostics, diagnostic => diagnostic.Severity == "Error").Message, StringComparison.Ordinal);
        Assert.NotEmpty((await client.GetEditorDecorationsAsync(new(codeBehind, 1))).Spans);
        Assert.NotEmpty((await client.GetEditorDecorationsAsync(new(order, 1))).Spans);
    }

    [Fact]
    public async Task AProjectThatCannotBeSavedDoesNotCostTheOthersTheirSavedModel()
    {
        using var workspace = new AdhocWorkspace();
        var good = Path.Combine(_root, "Good", "Good.csproj");
        var odd = Path.Combine(_root, "Odd", "Odd.csproj");
        var source = Path.Combine(_root, "Good", "Good.cs");
        foreach (var file in new[] { good, odd, source })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, file.EndsWith(".cs", StringComparison.Ordinal) ? "class Good { }" : "<Project />");
        }
        var goodId = ProjectId.CreateNewId();
        var oddId = ProjectId.CreateNewId();
        var solution = workspace.CurrentSolution
            .AddProject(ProjectInfo.Create(goodId, VersionStamp.Create(), "Good", "Good", LanguageNames.CSharp, good, compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary), parseOptions: CSharpParseOptions.Default))
            .AddDocument(DocumentId.CreateNewId(goodId), "Good.cs", SourceText.From("class Good { }"), filePath: source)
            .AddProject(ProjectInfo.Create(oddId, VersionStamp.Create(), "Odd", "Odd", LanguageNames.CSharp, odd));
        // A document without a file cannot be found again by the next start.
        solution = solution.AddDocument(DocumentId.CreateNewId(oddId), "Memory.cs", SourceText.From("class Memory { }"));
        var request = new LoadWorkspaceRequest(good);

        SolutionCache.Write(request, "10.0.0", solution, new Dictionary<string, ProjectDiscovery.EvaluatedProject?> { [odd] = null }, [], loadStarted: DateTime.UtcNow.AddMinutes(1));

        var entry = await SolutionCache.ReadAsync(request, "10.0.0", CancellationToken.None);
        Assert.Equal(good, Assert.Single(entry!.Projects).FilePath);
        // What is missing comes back with MSBuild, so this model is never taken for a complete one.
        Assert.Null(entry.Fingerprint);
        Assert.False(SolutionCache.IsCurrent(entry, null, CancellationToken.None));
        Assert.Equal("Odd (it has a file without a path)", entry.LeftOut);
    }

    [Fact]
    public void WhatASavedModelHasToDoWithoutIsNamedWithTheReason()
    {
        using var workspace = new AdhocWorkspace();
        var good = Path.Combine(_root, "Good.csproj");
        var bad = Path.Combine(_root, "Bad.csproj");
        Solution With(Solution solution, string name, string? path) => solution.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), name, name, LanguageNames.CSharp, path,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary), parseOptions: CSharpParseOptions.Default));
        var evaluated = new ProjectDiscovery.EvaluatedProject?[] { null }.ToDictionary(_ => bad, evaluation => evaluation);
        var none = new Dictionary<string, ProjectDiscovery.EvaluatedProject?>();

        var whole = With(workspace.CurrentSolution, "Good", good);
        Assert.Equal((true, null), (SolutionCache.CanSave(whole), SolutionCache.LeftOut(whole, none)));
        Assert.Equal("Bad (MSBuild could not evaluate it)", SolutionCache.LeftOut(whole, evaluated));

        var unnamed = With(whole, "Unnamed", null);
        Assert.Equal((true, "Unnamed (it has no project file)"), (SolutionCache.CanSave(unnamed), SolutionCache.LeftOut(unnamed, none)));
        Assert.Equal("Unnamed (it has no project file) and 1 more", SolutionCache.LeftOut(unnamed, evaluated));

        var nothing = With(workspace.CurrentSolution, "Unnamed", null);
        Assert.Equal((false, "Unnamed (it has no project file)"), (SolutionCache.CanSave(nothing), SolutionCache.LeftOut(nothing, none)));
    }

    [Fact]
    public async Task AModelThatNeverSparesAStartMSBuildSaysWhyAtEveryStart()
    {
        var solution = Path.Combine(_root, "Shop.slnx");
        var healthy = Path.Combine(_root, "Healthy", "Healthy.csproj");
        foreach (var file in new[] { healthy, Path.Combine(_root, "Broken", "Broken.csproj") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>"
                + (file == healthy ? "</Project>" : "<Import Project=\"Missing.props\" /></Project>"));
        }
        await File.WriteAllTextAsync(Path.Combine(_root, "Healthy", "HealthyType.cs"), "namespace Healthy; public sealed class HealthyType { }");
        Assert.Equal(0, (await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(_root, "restore", healthy), CancellationToken.None)).ExitCode);
        await File.WriteAllTextAsync(solution, "<Solution><Project Path=\"Healthy/Healthy.csproj\" /><Project Path=\"Broken/Broken.csproj\" /></Solution>");
        await using (var first = new WorkspaceClient())
        {
            var loaded = await first.LoadAsync(new LoadWorkspaceRequest(solution));
            Assert.Contains(loaded.Issues, issue => issue.Severity == "Info" && issue.Message.StartsWith("The saved project model has to do without Broken (", StringComparison.Ordinal));
            await WaitForSavedModelAsync(solution);
        }

        await using var client = new WorkspaceClient();
        var started = await client.LoadAsync(new LoadWorkspaceRequest(solution, UseCache: true));
        Assert.True(started.Cached);
        Assert.False(started.Verified);
        Assert.Contains(started.Issues, issue => issue.Severity == "Info" && issue.Message.Contains("as after every start while that model has to do without Broken (", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ModelsOfWorkspacesThatAreGoneNeverPushOutOneThatIsNot()
    {
        using var workspace = new AdhocWorkspace();
        var kept = Path.Combine(_root, "Kept.csproj");
        var current = Path.Combine(_root, "Current.csproj");
        foreach (var file in new[] { kept, current }) await File.WriteAllTextAsync(file, "<Project />");
        var cache = Path.GetDirectoryName(SolutionCache.FileFor(new LoadWorkspaceRequest(kept)))!;
        Directory.CreateDirectory(cache);
        async Task<string> SaveAsync(string name, string path, DateTime used)
        {
            var file = Path.Combine(cache, name);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { Format = 1, Path = path }));
            File.SetLastWriteTimeUtc(file, used);
            return file;
        }
        var old = await SaveAsync("kept.json", kept, DateTime.UtcNow.AddDays(-30));
        for (int index = 0; index < 30; index++) await SaveAsync($"gone{index}.json", Path.Combine(_root, "Gone", index + ".csproj"), DateTime.UtcNow.AddMinutes(-index));
        var abandoned = Path.Combine(cache, "abandoned.tmp");
        await File.WriteAllTextAsync(abandoned, "");
        File.SetLastWriteTimeUtc(abandoned, DateTime.UtcNow.AddDays(-1));
        var solution = workspace.CurrentSolution.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), "Current", "Current", LanguageNames.CSharp, current));

        SolutionCache.Write(new LoadWorkspaceRequest(current), "10.0.0", solution, new Dictionary<string, ProjectDiscovery.EvaluatedProject?>(), []);

        Assert.True(File.Exists(old));
        Assert.False(File.Exists(abandoned));
        Assert.Equal(2, Directory.GetFiles(cache).Length);
    }

    // The worker saves the model after answering the load, so it must stay alive until the file appears.
    // Other test classes may start workers while this class's cache folder is set, so wait for this project's file.
    private static async Task WaitForSavedModelAsync(string project)
    {
        var saved = SolutionCache.FileFor(new LoadWorkspaceRequest(project));
        for (var attempt = 0; attempt < 600 && !File.Exists(saved); attempt++) await Task.Delay(100);
        Assert.True(File.Exists(saved), "The worker did not save the project model.");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", _previousCache);
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
