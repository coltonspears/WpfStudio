using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Extract to UserControl through the language worker, for a project on disk that is not loaded: the worker finds the project file,
/// the root namespace it declares, the folders that hold XAML, the code-behind, and whether the project lists its files.
/// </summary>
public sealed class XamlExtractWorkerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-XamlExtract-" + Guid.NewGuid().ToString("N"));
    private const string Markup = "<UserControl x:Class=\"Shop.Views.OrderView\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n    <Grid>\n        <Border x:Name=\"card\" Grid.Row=\"1\" />\n    </Grid>\n</UserControl>\n";

    public XamlExtractWorkerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static XamlExtractRequest Request(string path, string text, string? name = null, string? folder = null) =>
        new(new XamlCompletionRequest(path, text, text.IndexOf("<Border", StringComparison.Ordinal) + 2, 3), Name: name, Folder: folder);

    [Fact]
    public async Task TheWorkerListsTheFoldersThatHoldXamlWithTheirNamespacesAndWhatTheyHold()
    {
        Write("Shop.App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <RootNamespace>Shop</RootNamespace>\n  </PropertyGroup>\n</Project>\n");
        var view = Write("Views/OrderView.xaml", Markup);
        Write("Views/OrderView.xaml.cs", "namespace Shop.Views;\npublic partial class OrderView { void A() => card.Focus(); }\n");
        Write("Controls/Card.xaml", "<UserControl />");
        Write("App.xaml", "<Application />");
        Write("obj/Debug/Generated.xaml", "<Grid />");
        Write("Models/Order.cs", "class Order { }");
        using var engine = new WorkspaceEngine();

        var plan = await engine.PlanXamlExtractAsync(Request(view, Markup), CancellationToken.None);
        Assert.Null(plan.Error);
        // The view's folder first, then the project folder, then the others by name; obj is build output and left out.
        Assert.Equal([Path.Combine(_root, "Views"), _root, Path.Combine(_root, "Controls")], plan.Folders!.Select(folder => folder.Path));
        Assert.Equal(["Shop.Views", "Shop", "Shop.Controls"], plan.Folders!.Select(folder => folder.Namespace));
        Assert.Equal(["Views", Path.GetFileName(_root) + " (project folder)", "Controls"], plan.Folders!.Select(folder => folder.Label));
        Assert.Contains("OrderView", plan.Folders![0].TakenFiles);
        Assert.Contains("Card", plan.Folders![2].TakenFiles);
        Assert.Null(plan.ProjectFile);
        // The code-behind on disk was read: it uses the element's name.
        var stop = Assert.Single(plan.Problems!, problem => problem.Stops);
        Assert.Contains("OrderView.xaml.cs uses card", stop.Message);
    }

    [Fact]
    public async Task ALegacyProjectWithoutARootNamespaceIsListedAndNamedAfterItsFile()
    {
        var project = Write("My-Shop.csproj", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Project ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n  <ItemGroup>\n    <Page Include=\"OrderView.xaml\" />\n  </ItemGroup>\n</Project>\n");
        var text = Markup.Replace(" x:Name=\"card\"", "", StringComparison.Ordinal);
        var view = Write("OrderView.xaml", text);
        using var engine = new WorkspaceEngine();

        var plan = await engine.PlanXamlExtractAsync(Request(view, text), CancellationToken.None);
        Assert.Equal("My_Shop", plan.Folders!.Single().Namespace);
        Assert.Equal("My-Shop.csproj", plan.ProjectFile);
        Assert.Empty(plan.Problems!);

        var result = await engine.ExtractXamlAsync(Request(view, text, "CardView", _root), CancellationToken.None);
        Assert.Null(result.Error);
        var documents = result.Edit!.Documents;
        Assert.Equal([Path.Combine(_root, "CardView.xaml"), Path.Combine(_root, "CardView.xaml.cs"), view, project], documents.Select(document => document.Path));
        Assert.StartsWith("<UserControl x:Class=\"My_Shop.CardView\"", documents[0].Edits.Single().NewText);
        Assert.Contains("<myshop:CardView Grid.Row=\"1\" />", WpfStudio.Workspace.Xaml.XamlRefactorings.ApplyEdits(text, documents[2].Edits));
        Assert.Contains("CardView.xaml.cs", documents[3].Edits.Single().NewText);
    }

    [Fact]
    public async Task AViewInNoProjectIsRefused()
    {
        var view = Write("Loose/OrderView.xaml", Markup);
        Write("Loose/Other/A.csproj", "<Project />");
        using var engine = new WorkspaceEngine();
        var plan = await engine.PlanXamlExtractAsync(Request(view, Markup), CancellationToken.None);
        // A project in a folder below the view's does not hold it.
        Assert.Equal("This view is in no project. Open the project that holds it, then extract.", plan.Error);
        Assert.Equal(plan.Error, (await engine.ExtractXamlAsync(Request(view, Markup, "CardView", Path.GetDirectoryName(view)), CancellationToken.None)).Error);
    }
}
