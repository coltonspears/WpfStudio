using System.Collections.ObjectModel;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Shell.Tests;

/// <summary>Solution Explorer's file commands against a real temporary solution, with the shell replaced by a recording host.</summary>
public sealed partial class SolutionExplorerFileOperationsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-Explorer-").FullName;
    private readonly ObservableCollection<WorkspaceProject> _projects = [];
    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string text, params string[] parts)
    {
        var path = At(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>A solution with one project, its files on disk and listed in the model as the worker lists them.</summary>
    private (SolutionExplorerViewModel Explorer, FileHost Host) Open(bool sdkStyle, string projectText, params string[] files)
    {
        var projectPath = Write(projectText, "Shop", "Shop.csproj");
        foreach (var file in files) Write(file.EndsWith(".cs", StringComparison.Ordinal) ? $"namespace Shop.Models;\n\npublic class {Path.GetFileNameWithoutExtension(file).Split('.')[0]} {{ }}\n" : "<UserControl />", ["Shop", .. file.Split('/')]);
        var project = new WorkspaceProject("shop", "Shop", projectPath, "net10.0", null, true,
            files.Select(file => new WorkspaceFile(At(["Shop", .. file.Split('/')]), Path.GetFileName(file), "Compile")).ToArray(), IsSdkStyle: sdkStyle);
        _projects.Add(project);
        var host = new FileHost { WorkspacePath = Write("", "Shop.sln") };
        var explorer = new SolutionExplorerViewModel(host, _projects, host.Desktop, host.Desktop)
        {
            EvaluateProject = (_, _) => Task.FromResult<ScaffoldProjectContext?>(new("Shop", false, false, false, true, true, true) { LanguageVersion = "14.0", TargetFramework = "net10.0" })
        };
        explorer.AttachFileOperations();
        explorer.Rebuild(keepState: false);
        ExplorerNode.ExpandAll(explorer.Nodes);
        return (explorer, host);
    }

    private const string SdkProject = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";
    private const string LegacyProject = "<Project ToolsVersion=\"15.0\">\n  <ItemGroup>\n    <Compile Include=\"Models\\Order.cs\" />\n  </ItemGroup>\n</Project>\n";

    private static ExplorerNode? Find(IEnumerable<ExplorerNode> nodes, string path)
    {
        foreach (var node in nodes)
        {
            if (node.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && node.Kind is ExplorerNodeKind.File or ExplorerNodeKind.Folder) return node;
            if (Find(node.Children, path) is { } found) return found;
        }
        return null;
    }

    private static void Select(SolutionExplorerViewModel explorer, string path) => explorer.SelectedNode = Find(explorer.Nodes, path) ?? throw new InvalidOperationException(path + " is not in the tree");

    [Fact]
    public async Task AddingAClassWritesItInTheFoldersNamespaceOpensItInsideTheTypeAndShowsItAtOnce()
    {
        var (explorer, host) = Open(true, SdkProject, "Models/Order.cs");
        Select(explorer, At("Shop", "Models"));

        await explorer.AddItemCommand.ExecuteAsync("Class");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Order";
        Assert.Equal("Order.cs already exists in this folder.", form.Problem);
        Assert.False(form.AcceptCommand.CanExecute(null));
        form.Name = "Customer";
        Assert.True(form.AcceptCommand.CanExecute(null));
        await form.AcceptCommand.ExecuteAsync(null);

        var path = At("Shop", "Models", "Customer.cs");
        var text = File.ReadAllText(path);
        Assert.Equal("namespace Shop.Models;\r\n\r\npublic class Customer\r\n{\r\n    \r\n}\r\n", text);
        Assert.Equal((path, text.IndexOf("    ", StringComparison.Ordinal) + 4), Assert.Single(host.OpenedAt));
        Assert.Null(explorer.Form);
        Assert.NotNull(Find(explorer.Nodes, path));
        Assert.Contains("Added Customer.cs", host.Changed);
        Assert.Empty(host.Reviewed);
    }

    [Fact]
    public async Task ANewEmptyFolderStaysInTheTreeWhenTheTreeIsRebuiltFromTheModel()
    {
        var (explorer, _) = Open(true, SdkProject, "Models/Order.cs");
        Select(explorer, At("Shop", "Models"));
        await explorer.AddItemCommand.ExecuteAsync("Folder");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "bin";
        Assert.Contains("kept for build output", form.Problem);
        form.Name = "Billing";
        await form.AcceptCommand.ExecuteAsync(null);

        Assert.True(Directory.Exists(At("Shop", "Models", "Billing")));
        explorer.Rebuild(keepState: true);
        ExplorerNode.ExpandAll(explorer.Nodes);
        Assert.NotNull(Find(explorer.Nodes, At("Shop", "Models", "Billing")));
    }

    [Fact]
    public async Task RenamingAFileMovesItsOpenTabAndTheTreeFollowsWithoutAReload()
    {
        var (explorer, host) = Open(true, SdkProject, "Models/Order.cs");
        var order = At("Shop", "Models", "Order.cs");
        Select(explorer, order);

        await explorer.RenameCommand.ExecuteAsync(null);
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        Assert.True(form.OfferTypeRename);
        Assert.Equal("Order.cs", form.Name);
        form.Name = "Invoice.cs";
        await form.AcceptCommand.ExecuteAsync(null);

        Assert.Equal([(order, "Order", "Invoice")], host.TypeRenames);
        Assert.False(File.Exists(order));
        Assert.True(File.Exists(At("Shop", "Models", "Invoice.cs")));
        Assert.Equal([new FileMove(order, At("Shop", "Models", "Invoice.cs"), false)], host.Followed);
        Assert.Null(Find(explorer.Nodes, order));
        Assert.NotNull(Find(explorer.Nodes, At("Shop", "Models", "Invoice.cs")));
        // A rebuild from the model as it was before the refresh still shows the new name.
        explorer.Rebuild(keepState: true);
        ExplorerNode.ExpandAll(explorer.Nodes);
        Assert.Null(Find(explorer.Nodes, order));
    }

    [Fact]
    public async Task DeletingAViewAsksNamingItsCodeBehindAndSendsBothToTheRecycleBin()
    {
        var (explorer, host) = Open(true, SdkProject, "Views/OrderView.xaml", "Views/OrderView.xaml.cs", "Models/Order.cs");
        var view = At("Shop", "Views", "OrderView.xaml");
        Select(explorer, view);

        host.Dialogs.Confirmations.Enqueue(false);
        await explorer.DeleteCommand.ExecuteAsync(null);
        Assert.True(File.Exists(view));
        Assert.Empty(host.Recycled);

        host.Modified.Add(view + ".cs");
        host.Dialogs.Confirmations.Enqueue(true);
        await explorer.DeleteCommand.ExecuteAsync(null);
        Assert.Equal([view, view + ".cs"], host.Recycled);
        Assert.Equal([view, view + ".cs"], host.Closed);
        Assert.Null(Find(explorer.Nodes, view));
        Assert.Null(Find(explorer.Nodes, view + ".cs"));
        Assert.NotNull(Find(explorer.Nodes, At("Shop", "Models", "Order.cs")));
    }

    [Fact]
    public async Task WhenTheRecycleBinRefusesTheProjectFileAndTheUnsavedTabsStayAsTheyWere()
    {
        var (explorer, host) = Open(false, LegacyProject, "Models/Order.cs");
        var order = At("Shop", "Models", "Order.cs");
        Select(explorer, order);
        host.Modified.Add(order);
        host.RecycleProblem = "Order.cs is open in another program.";

        host.Dialogs.Confirmations.Enqueue(true);
        var failure = await Assert.ThrowsAsync<IOException>(() => explorer.DeleteCommand.ExecuteAsync(null));

        Assert.Equal("Order.cs is open in another program.", failure.Message);
        Assert.Single(host.Reviewed);
        Assert.True(File.Exists(order));
        Assert.Equal(LegacyProject, File.ReadAllText(At("Shop", "Shop.csproj")));
        Assert.False(host.Saved);
        Assert.Empty(host.Closed);
        Assert.NotNull(Find(explorer.Nodes, order));

        host.RecycleProblem = null;
        host.Dialogs.Confirmations.Enqueue(true);
        await explorer.DeleteCommand.ExecuteAsync(null);
        Assert.False(File.Exists(order));
        Assert.DoesNotContain("Order.cs", File.ReadAllText(At("Shop", "Shop.csproj")), StringComparison.Ordinal);
        Assert.Equal([order], host.Closed);
    }

    [Fact]
    public async Task ARenameGoesBackWhenTheProjectFileCannotBeUpdated()
    {
        var (explorer, host) = Open(false, LegacyProject, "Models/Order.cs");
        var order = At("Shop", "Models", "Order.cs");
        var invoice = At("Shop", "Models", "Invoice.cs");

        // A project file that cannot be read stops the rename before anything moves.
        host.ProjectFileProblem = "Shop.csproj has unsaved edits.";
        Select(explorer, order);
        await explorer.RenameCommand.ExecuteAsync(null);
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Invoice.cs";
        await Assert.ThrowsAsync<InvalidOperationException>(() => form.AcceptCommand.ExecuteAsync(null));
        Assert.True(File.Exists(order));
        Assert.Empty(host.TypeRenames);
        Assert.Empty(host.Followed);

        // Declining the project file change renames nothing, the type included: it is reviewed before the type is renamed.
        host.ProjectFileProblem = null;
        host.Accept = false;
        await form.AcceptCommand.ExecuteAsync(null);
        Assert.Equal("Nothing was renamed: the project file change was declined.", host.Status);
        Assert.True(File.Exists(order));
        Assert.Empty(host.TypeRenames);
        Assert.Empty(host.Followed);

        // A project file change that fails after review takes the file, its tab and the type rename back, and says so.
        host.Accept = true;
        host.ApplyProblem = "Shop.csproj could not be saved.";
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => form.AcceptCommand.ExecuteAsync(null));
        Assert.Equal("Shop.csproj could not be saved. The files keep their old names. The type rename was undone.", failure.Message);
        Assert.Equal([(order, "Order", "Invoice")], host.TypeRenames);
        Assert.Equal(1, host.TypeRenamesUndone);
        Assert.True(File.Exists(order));
        Assert.False(File.Exists(invoice));
        Assert.Equal([new FileMove(order, invoice, false), new FileMove(invoice, order, false)], host.Followed);
        Assert.Equal(LegacyProject, File.ReadAllText(At("Shop", "Shop.csproj")));
    }

    [Fact]
    public async Task ALinkedFileIsNeverDeletedRenamedOrMovedOnlyRemovedFromTheProject()
    {
        var shared = Write("public static class Version { }\n", "Shared", "Version.cs");
        var projectText = "<Project ToolsVersion=\"15.0\">\n  <ItemGroup>\n    <Compile Include=\"Models\\Order.cs\" />\n    <Compile Include=\"..\\Shared\\Version.cs\">\n      <Link>Version.cs</Link>\n    </Compile>\n  </ItemGroup>\n</Project>\n";
        var projectPath = Write(projectText, "Shop", "Shop.csproj");
        var order = Write("namespace Shop.Models;\n\npublic class Order { }\n", "Shop", "Models", "Order.cs");
        var project = new WorkspaceProject("shop", "Shop", projectPath, "net10.0", null, true,
            [new WorkspaceFile(order, "Order.cs", "Compile"), new WorkspaceFile(shared, "Version.cs", "Compile")], IsSdkStyle: false);
        var host = new FileHost { WorkspacePath = Write("", "Shop.sln") };
        var explorer = new SolutionExplorerViewModel(host, [project], new FakeDesktop(), new FakeDesktop());
        explorer.AttachFileOperations();
        explorer.Rebuild(keepState: false);
        ExplorerNode.ExpandAll(explorer.Nodes);

        var link = Find(explorer.Nodes, shared) ?? throw new InvalidOperationException("The linked file is not in the tree");
        Assert.True(link.IsLinkedItem);
        Assert.False(link.IsProjectItem);
        Assert.False(link.CanPasteInto);
        static IEnumerable<ExplorerNode> All(IEnumerable<ExplorerNode> nodes) => nodes.SelectMany(node => All(node.Children).Prepend(node));
        // The folders the tree shows on the way to the linked file are neither items nor places to put things.
        var above = All(explorer.Nodes).Where(node => node.Kind == ExplorerNodeKind.Folder && !Path.GetFullPath(node.Path).StartsWith(At("Shop") + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(above);
        Assert.All(above, folder => { Assert.False(folder.IsProjectItem); Assert.False(folder.IsContainer); });

        explorer.SelectedNode = link;
        host.Dialogs.Confirmations.Enqueue(true);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.DeleteCommand.ExecuteAsync(null));
        Assert.Contains("can only be removed from the project", refused.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.RenameCommand.ExecuteAsync(null));
        Assert.Null(explorer.Form);
        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.DropCommand.ExecuteAsync(new ExplorerDrop([link], Find(explorer.Nodes, At("Shop", "Models"))!, false)));
        // Pasting into a folder above the link is refused too.
        Select(explorer, order);
        explorer.CopyItemCommand.Execute(null);
        explorer.SelectedNode = above[0];
        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.PasteCommand.ExecuteAsync(null));
        Assert.Empty(host.Recycled);
        Assert.True(File.Exists(shared));
        Assert.Equal(["Version.cs"], Directory.EnumerateFiles(At("Shared")).Select(Path.GetFileName));

        explorer.SelectedNode = link;
        await explorer.RemoveLinkFromProjectCommand.ExecuteAsync(null);
        Assert.True(File.Exists(shared));
        Assert.DoesNotContain("Version.cs", File.ReadAllText(projectPath), StringComparison.Ordinal);
        Assert.Contains("Models\\Order.cs", File.ReadAllText(projectPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PastingOntoATakenNameAsksAndKeepsBothNeverReplacing()
    {
        var (explorer, host) = Open(true, SdkProject, "Models/Order.cs", "Archive/Order.cs");
        File.WriteAllText(At("Shop", "Archive", "Order.cs"), "old");
        Select(explorer, At("Shop", "Models", "Order.cs"));
        explorer.CopyItemCommand.Execute(null);
        Assert.True(explorer.HasFileClipboard);
        Select(explorer, At("Shop", "Archive"));

        host.Dialogs.Confirmations.Enqueue(false);
        await explorer.PasteCommand.ExecuteAsync(null);
        Assert.False(File.Exists(At("Shop", "Archive", "Order - Copy.cs")));

        host.Dialogs.Confirmations.Enqueue(true);
        await explorer.PasteCommand.ExecuteAsync(null);
        Assert.Equal("old", File.ReadAllText(At("Shop", "Archive", "Order.cs")));
        Assert.True(File.Exists(At("Shop", "Archive", "Order - Copy.cs")));
        Assert.True(File.Exists(At("Shop", "Models", "Order.cs")));
        Assert.NotNull(Find(explorer.Nodes, At("Shop", "Archive", "Order - Copy.cs")));
    }

    [Fact]
    public async Task FilesFromWindowsAreCopiedInByDropAndPaste()
    {
        var (explorer, host) = Open(true, SdkProject, "Models/Order.cs");
        var outside = Directory.CreateDirectory(At("Downloads")).FullName;
        string first = Path.Combine(outside, "First.cs"), second = Path.Combine(outside, "Second.cs");
        File.WriteAllText(first, "class First;");
        File.WriteAllText(second, "class Second;");
        var models = Find(explorer.Nodes, At("Shop", "Models"))!;

        await explorer.DropCommand.ExecuteAsync(new ExplorerDrop([], models, Copy: true) { Files = [first] });
        Assert.True(File.Exists(At("Shop", "Models", "First.cs")));
        Assert.True(File.Exists(first));

        Select(explorer, At("Shop", "Models", "Order.cs"));
        explorer.CopyItemCommand.Execute(null);
        Assert.Equal([At("Shop", "Models", "Order.cs")], host.Desktop.Files);

        // Copied in File Explorer since, so this is what Paste means.
        host.Desktop.Files = [second];
        Select(explorer, At("Shop", "Models"));
        await explorer.PasteCommand.ExecuteAsync(null);
        Assert.True(File.Exists(At("Shop", "Models", "Second.cs")));
        Assert.False(File.Exists(At("Shop", "Models", "Order - Copy.cs")));
    }

    [Fact]
    public async Task ALegacyProjectListsANewClassAfterReviewAndNothingStaysWhenTheReviewIsDeclined()
    {
        var (explorer, host) = Open(false, LegacyProject, "Models/Order.cs");
        Select(explorer, At("Shop", "Models"));

        host.Accept = false;
        await explorer.AddItemCommand.ExecuteAsync("Class");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Customer";
        await form.AcceptCommand.ExecuteAsync(null);
        Assert.False(File.Exists(At("Shop", "Models", "Customer.cs")));
        Assert.Contains("<Compile Include=\"Models\\Customer.cs\" />", Assert.Single(host.Reviewed).After);

        host.Accept = true;
        await form.AcceptCommand.ExecuteAsync(null);
        Assert.True(File.Exists(At("Shop", "Models", "Customer.cs")));
        Assert.Contains("<Compile Include=\"Models\\Customer.cs\" />", File.ReadAllText(At("Shop", "Shop.csproj")));
    }

    [Fact]
    public async Task MovingAFileIntoAnotherFolderOffersToAdjustItsNamespaceThroughReview()
    {
        var (explorer, host) = Open(true, SdkProject, "Models/Order.cs", "Billing/Invoice.cs");
        Select(explorer, At("Shop", "Models", "Order.cs"));
        explorer.CutItemCommand.Execute(null);
        Select(explorer, At("Shop", "Billing"));

        host.Dialogs.Confirmations.Enqueue(true);
        await explorer.PasteCommand.ExecuteAsync(null);

        Assert.True(File.Exists(At("Shop", "Billing", "Order.cs")));
        Assert.False(explorer.HasFileClipboard);
        var change = Assert.Single(host.Reviewed);
        Assert.StartsWith("namespace Shop.Billing;", change.After, StringComparison.Ordinal);
        Assert.False(host.Saved);
    }

    [Fact]
    public async Task AMoveOrCopyReadsAndReviewsTheProjectFileFirstAndIsPutBackWhenItCannotBeSaved()
    {
        var (explorer, host) = Open(false, LegacyProject, "Models/Order.cs", "Billing/Invoice.cs");
        var order = At("Shop", "Models", "Order.cs");
        var moved = At("Shop", "Billing", "Order.cs");
        Select(explorer, order);
        explorer.CutItemCommand.Execute(null);
        Select(explorer, At("Shop", "Billing"));

        // A project file that cannot be read stops the move before anything moves.
        host.ProjectFileProblem = "Shop.csproj has unsaved edits.";
        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.PasteCommand.ExecuteAsync(null));
        Assert.True(File.Exists(order));
        Assert.Empty(host.Followed);
        Assert.Empty(host.Reviewed);

        // Declining the review moves nothing.
        host.ProjectFileProblem = null;
        host.Accept = false;
        await explorer.PasteCommand.ExecuteAsync(null);
        Assert.True(File.Exists(order));
        Assert.Contains("Billing\\Order.cs", Assert.Single(host.Reviewed).After, StringComparison.Ordinal);
        Assert.Empty(host.Followed);

        // A project file that cannot be saved after the move puts the file and its tab back.
        host.Accept = true;
        host.ApplyProblem = "Shop.csproj could not be saved.";
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.PasteCommand.ExecuteAsync(null));
        Assert.EndsWith("The files were moved back.", failure.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(order));
        Assert.False(File.Exists(moved));
        Assert.Equal([new FileMove(order, moved, false), new FileMove(moved, order, false)], host.Followed);
        Assert.Equal(LegacyProject, File.ReadAllText(At("Shop", "Shop.csproj")));

        // A copy that cannot be listed is removed again.
        Select(explorer, order);
        explorer.CopyItemCommand.Execute(null);
        Select(explorer, At("Shop", "Billing"));
        failure = await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.PasteCommand.ExecuteAsync(null));
        Assert.EndsWith("The copies were removed.", failure.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(moved));
        Assert.Equal(["Invoice.cs"], Directory.EnumerateFiles(At("Shop", "Billing")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task AReferenceThatWouldCloseACircleIsOfferedTurnedOff()
    {
        var core = new WorkspaceProject("core", "Core", At("Core", "Core.csproj"), "net10.0", null, false, []);
        var app = new WorkspaceProject("app", "App", At("App", "App.csproj"), "net10.0", null, true, [], Dependencies: [new("Project", "Core", null, At("Core", "Core.csproj"))]);
        var host = new FileHost { WorkspacePath = At("Shop.sln") };
        var explorer = new SolutionExplorerViewModel(host, new ObservableCollection<WorkspaceProject> { app, core }, new FakeDesktop(), new FakeDesktop());
        explorer.Rebuild(keepState: false);
        explorer.SelectedNode = explorer.Nodes[0].Children.Single(node => node.Name == "Core");

        await explorer.AddProjectReferenceCommand.ExecuteAsync(null);
        var form = Assert.IsType<ProjectReferenceForm>(explorer.Form);
        var choice = Assert.Single(form.Choices);
        Assert.Equal("App", choice.Name);
        Assert.False(choice.IsEnabled);
        Assert.Equal("App already references Core.", choice.Reason);
    }

    [Fact]
    public async Task ARecycleBinThatStopsPartWaySaysWhatWentAndWhatStayed()
    {
        var (explorer, host) = Open(true, SdkProject, "Views/OrderView.xaml", "Views/OrderView.xaml.cs");
        var view = At("Shop", "Views", "OrderView.xaml");
        Select(explorer, view);
        host.RecycleProblem = "OrderView.xaml.cs is open in another program.";
        host.RecyclePartly = true;

        host.Dialogs.Confirmations.Enqueue(true);
        await explorer.DeleteCommand.ExecuteAsync(null);

        Assert.Equal("OrderView.xaml.cs is open in another program. Moved OrderView.xaml to the Recycle Bin; OrderView.xaml.cs stayed.", Assert.Single(host.Changed));
        Assert.Equal([view], host.Closed);
        Assert.Null(Find(explorer.Nodes, view));
        Assert.True(File.Exists(view + ".cs"));
    }

    [Fact]
    public async Task DotnetDoesNotRewriteASolutionWithUnsavedEditsInATab()
    {
        var (explorer, host) = Open(true, SdkProject, "Models/Order.cs");
        explorer.SelectedNode = explorer.Nodes.SelectMany(node => node.Children.Prepend(node)).First(node => node.IsProjectNode);
        host.Modified.Add(host.WorkspacePath!);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.RemoveProjectFromSolutionCommand.ExecuteAsync(null));
        Assert.Equal("Shop.sln has unsaved edits. Save or undo them first: dotnet changes the file on disk.", refused.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.AddExistingProjectCommand.ExecuteAsync(null));
        Assert.Empty(host.DotNetRuns);

        host.Modified.Clear();
        host.Dialogs.Confirmations.Enqueue(true);
        await explorer.RemoveProjectFromSolutionCommand.ExecuteAsync(null);
        Assert.Equal("remove", Assert.Single(host.DotNetRuns)[2]);
    }

    /// <summary>The shell's side of the file commands, recorded instead of carried out where it needs the real shell.</summary>
    private sealed class FileHost : ISolutionExplorerFileHost
    {
        public FakeDesktop Desktop { get; } = new();
        public string? WorkspacePath { get; set; }
        public string Status { get; private set; } = "";
        public FakeDialogs Dialogs { get; } = new();
        public bool Accept { get; set; } = true;
        public bool Saved { get; private set; }
        public List<FileChange> Reviewed { get; } = [];
        public List<(string Path, int Offset)> OpenedAt { get; } = [];
        public List<string> Changed { get; } = [];
        public List<FileMove> Followed { get; } = [];
        public List<string> Closed { get; } = [];
        public List<string> Recycled { get; } = [];
        public HashSet<string> Modified { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Path, string Type, string NewName)> TypeRenames { get; } = [];
        /// <summary>Set to make reading a project file fail with it, as when the project file has unsaved edits in a tab.</summary>
        public string? ProjectFileProblem { get; set; }
        /// <summary>Set to make applying an accepted change fail with it, after review.</summary>
        public string? ApplyProblem { get; set; }
        /// <summary>Set to make the Recycle Bin refuse with it, as Windows does for a locked file or a cancelled warning.</summary>
        public string? RecycleProblem { get; set; }
        public bool RecyclePartly { get; set; }

        public string? StartupProjectPath => null;
        public void SetStartupProject(WorkspaceProject project) { }
        public event Action? DocumentsChanged { add { } remove { } }
        public IReadOnlyList<string> WorkspaceFiles => [];
        public IReadOnlyList<string> OpenDocumentPaths => [.. Modified];
        public IReadOnlyDictionary<string, string> OpenDocumentTexts() => new Dictionary<string, string>();
        public (string Path, int Line)? ActiveLocation => null;
        public string? SelectedExplorerFile => null;
        IUserDialogService IWorkbenchHost.Dialogs => Dialogs;
        public CancellationToken Lifetime => CancellationToken.None;
        public Task GuardAsync(Func<Task> action) => action();
        public void ReportStatus(string status) => Status = status;
        public Task NavigateAsync(string path, int line, int column) => Task.CompletedTask;
        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);

        public IFileDialogService Files => Dialogs;
        public IRecycleBin RecycleBin => new Bin(this);
        public string? SdkVersion => "10.0.100";
        public bool IsDocumentModified(string path) => Modified.Contains(path);
        public Task<string> ReadProjectFileAsync(string projectPath) => ProjectFileProblem is { } problem ? throw new InvalidOperationException(problem) : File.ReadAllTextAsync(projectPath);
        public async Task<bool> ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string notes, bool save, Func<Task<bool>>? beforeApply = null)
        {
            Reviewed.AddRange(changes);
            if (!Accept) return false;
            if (beforeApply is not null && !await beforeApply()) return false;
            if (ApplyProblem is { } problem) throw new IOException(problem);
            if (save) { Saved = true; foreach (var change in changes) await File.WriteAllTextAsync(change.Path, change.After); }
            return true;
        }
        public Task<bool> RenameTypeAsync(string path, string typeName, string newName) { TypeRenames.Add((path, typeName, newName)); return Task.FromResult(true); }
        public int TypeRenamesUndone { get; private set; }
        public Task<string?> UndoTypeRenameAsync() { TypeRenamesUndone++; return Task.FromResult<string?>(null); }
        public Task FollowMovesAsync(IReadOnlyList<FileMove> moves) { Followed.AddRange(moves); return Task.CompletedTask; }
        public Task CloseDocumentsAsync(IReadOnlyList<string> paths) { Closed.AddRange(paths); return Task.CompletedTask; }
        public Task OpenAtAsync(string path, int offset) { OpenedAt.Add((path, offset)); return Task.CompletedTask; }
        public void ProjectFilesChanged(string status) => Changed.Add(status);
        public List<IReadOnlyList<string>> DotNetRuns { get; } = [];
        public Task<string> RunDotNetAsync(string title, IReadOnlyList<string> arguments, string workingDirectory, bool showOutput = true) { DotNetRuns.Add(arguments); return Task.FromResult(""); }
        public Task ReloadWorkspaceAsync() => Task.CompletedTask;
        public Task<(IReadOnlyList<string> Sdks, IReadOnlyList<string> Runtimes)> ReadInventoryAsync(string directory) => Task.FromResult<(IReadOnlyList<string>, IReadOnlyList<string>)>((["10.0.100"], []));
        public Task OpenTerminalAsync(string directory) => Task.CompletedTask;

        /// <summary>Deletes for good, which is what the test folder wants, and remembers what it was given.</summary>
        private sealed class Bin(FileHost host) : IRecycleBin
        {
            public bool TryRecycle(IReadOnlyList<string> paths, out string? error)
            {
                error = host.RecycleProblem;
                // Windows stopping part way: the first item went, then it gave up.
                if (error is not null && host.RecyclePartly) { host.Recycled.Add(paths[0]); File.Delete(paths[0]); }
                if (error is not null) return false;
                host.Recycled.AddRange(paths);
                foreach (var path in paths) { if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path); }
                return true;
            }
        }
    }
}
