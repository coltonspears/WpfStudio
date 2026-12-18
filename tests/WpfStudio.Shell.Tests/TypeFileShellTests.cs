using WpfStudio.App.Features.TypeFiles;
using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Move type to its own file, Rename file to match type and Sync namespaces with folders in the shell: when each is enabled, that
/// each goes through the change review and writes nothing before it is accepted, what the form sends, and refusals in the status bar.
/// </summary>
public sealed class TypeFileShellTests
{
    private const string TwoTypes = "namespace Shop;\n\npublic class Customer { }\n\npublic class Order { }\n";

    /// <summary>A restored class library with the given files, loaded in the language worker and the shell.</summary>
    private static async Task<string> LoadAsync(ShellTestContext test, params (string Name, string Text)[] files)
    {
        string project = await test.CreateFileAsync("Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><RootNamespace>Shop</RootNamespace></PropertyGroup></Project>");
        foreach (var (name, text) in files) await test.CreateFileAsync(name, text);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore, "Debug"))).ExitCode);
        test.Shell.Workspace = await test.Workspace.LoadAsync(new(project));
        return project;
    }

    private static async Task OpenAtAsync(ShellTestContext test, string path, string marker)
    {
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.CaretOffset = editor.State.Content.IndexOf(marker, StringComparison.Ordinal) + 1;
        await test.Shell.RefreshTypeFileOfferAsync();
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 400 && !condition(); attempt++) await Task.Delay(25);
        Assert.True(condition());
    }

    [Fact]
    public async Task MoveIsEnabledOnlyOnATypeThatCanMoveAndRenameOnlyWhereTheNameDiffers()
    {
        await using var test = new ShellTestContext();
        Assert.False(test.Shell.MoveTypeToFileCommand.CanExecute(null));
        Assert.False(test.Shell.RenameFileToTypeCommand.CanExecute(null));
        Assert.False(test.Shell.SyncNamespacesCommand.CanExecute(null));
        await LoadAsync(test, ("Customer.cs", TwoTypes), ("Class1.cs", "namespace Shop;\n\npublic class Invoice { }\n"), ("Notes.txt", "Customer"));
        Assert.True(test.Shell.SyncNamespacesCommand.CanExecute(null));

        await OpenAtAsync(test, Path.Combine(test.Root, "Customer.cs"), "class Order");
        Assert.True(test.Shell.MoveTypeToFileCommand.CanExecute(null));
        Assert.False(test.Shell.RenameFileToTypeCommand.CanExecute(null));

        // Customer already lives in Customer.cs, and two types offer no single name for the file.
        test.Shell.ActiveDocument!.State.CaretOffset = TwoTypes.IndexOf("class Customer", StringComparison.Ordinal) + 1;
        Assert.False(test.Shell.MoveTypeToFileCommand.CanExecute(null));
        await test.Shell.RefreshTypeFileOfferAsync();
        Assert.False(test.Shell.MoveTypeToFileCommand.CanExecute(null));

        await OpenAtAsync(test, Path.Combine(test.Root, "Class1.cs"), "class Invoice");
        Assert.True(test.Shell.RenameFileToTypeCommand.CanExecute(null));

        await OpenAtAsync(test, Path.Combine(test.Root, "Notes.txt"), "Customer");
        Assert.False(test.Shell.MoveTypeToFileCommand.CanExecute(null));
        Assert.False(test.Shell.RenameFileToTypeCommand.CanExecute(null));
    }

    [Fact]
    public async Task MovingATypeGoesThroughTheReviewAndWritesNothingUntilAccepted()
    {
        await using var test = new ShellTestContext();
        await LoadAsync(test, ("Customer.cs", TwoTypes));
        string source = Path.Combine(test.Root, "Customer.cs"), target = Path.Combine(test.Root, "Order.cs");
        await OpenAtAsync(test, source, "class Order");

        Task cancelled = test.Shell.MoveTypeToFileCommand.ExecuteAsync(null);
        await WaitForAsync(() => test.Shell.IsPreviewOpen);
        Assert.Equal(2, test.Shell.ChangeReview.Changes.Count);
        test.Shell.ChangeReview.CancelCommand.Execute(null);
        await cancelled.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(File.Exists(target));
        Assert.Equal(TwoTypes, test.Store.Find(source)!.Content);

        Task operation = test.Shell.MoveTypeToFileCommand.ExecuteAsync(null);
        await WaitForAsync(() => test.Shell.IsPreviewOpen);
        Assert.False(File.Exists(target));
        Assert.Equal(TwoTypes, await File.ReadAllTextAsync(source));
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await operation.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("namespace Shop;\n\npublic class Customer { }\n", test.Store.Find(source)!.Content);
        Assert.Equal("namespace Shop;\n\npublic class Order { }\n", test.Store.Find(target)!.Content);
        // Applied to the buffers only: the disk changes when the user saves.
        Assert.Equal(TwoTypes, await File.ReadAllTextAsync(source));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task RenamingTheFileGoesThroughTheReviewAndTheTabFollows()
    {
        await using var test = new ShellTestContext();
        const string text = "namespace Shop;\n\npublic class Invoice { }\n";
        await LoadAsync(test, ("Class1.cs", text));
        string source = Path.Combine(test.Root, "Class1.cs"), target = Path.Combine(test.Root, "Invoice.cs");
        await OpenAtAsync(test, source, "class Invoice");

        Task operation = test.Shell.RenameFileToTypeCommand.ExecuteAsync(null);
        await WaitForAsync(() => test.Shell.IsPreviewOpen);
        Assert.Contains(test.Shell.ChangeReview.Changes, change => change.Path.Equals(target, StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(target));
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await operation.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(File.Exists(source));
        Assert.Equal(text, await File.ReadAllTextAsync(target));
        Assert.Equal(target, test.Shell.ActiveDocument!.State.Path, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MovingTheOnlyTypeOfAFileRenamesItThroughTheReview()
    {
        await using var test = new ShellTestContext();
        await LoadAsync(test, ("Class1.cs", "namespace Shop;\n\npublic class Invoice { }\n"));
        string source = Path.Combine(test.Root, "Class1.cs");
        await OpenAtAsync(test, source, "class Invoice");

        Task operation = test.Shell.MoveTypeToFileCommand.ExecuteAsync(null);
        await WaitForAsync(() => test.Shell.IsPreviewOpen);
        test.Shell.ChangeReview.CancelCommand.Execute(null);
        await operation.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(File.Exists(source));
        Assert.Equal("Nothing was renamed.", test.Shell.Status);
    }

    [Fact]
    public async Task ARefusalShowsItsReasonAndOpensNoReview()
    {
        await using var test = new ShellTestContext();
        const string nested = "namespace Shop;\n\npublic class Customer\n{\n    public class Address { }\n}\n\npublic class Order { }\n";
        await LoadAsync(test, ("Customer.cs", nested));
        await OpenAtAsync(test, Path.Combine(test.Root, "Customer.cs"), "class Address");
        Assert.False(test.Shell.MoveTypeToFileCommand.CanExecute(null));

        // Run anyway, as the palette would after the caret moved: the worker's reason reaches the status bar.
        await test.Shell.MoveTypeToFileCommand.ExecuteAsync(null);
        Assert.False(test.Shell.IsPreviewOpen);
        Assert.Contains("nested", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAWorkerTheCommandsSayWhy()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("Customer.cs", TwoTypes);
        await test.Shell.OpenDocumentAsync(path);
        await test.Shell.MoveTypeToFileCommand.ExecuteAsync(null);
        Assert.Contains("language worker is not running", test.Shell.Status, StringComparison.Ordinal);
        await test.Shell.RenameFileToTypeCommand.ExecuteAsync(null);
        Assert.Contains("language worker is not running", test.Shell.Status, StringComparison.Ordinal);
        Assert.False(test.Shell.IsPreviewOpen);
    }

    [Fact]
    public async Task TheFormSendsTheChosenScopeAndTheXamlChoice()
    {
        var form = new TypeFileSyncViewModel();
        var shown = form.ShowAsync(@"C:\Shop\Models\Customer.cs", @"C:\Shop\Shop.csproj", "Shop");
        Assert.True(form.IsOpen);
        Assert.Equal(TypeFileScope.CurrentProject, form.Scope!.Scope);
        Assert.True(form.UpdateXaml);
        Assert.Equal("Root namespace of the project + folder path", form.RuleText);
        Assert.Equal(["Current file (Customer.cs)", "Current folder (Models)", "Current project (Shop)", "Whole solution"], form.Scopes.Select(scope => scope.Label));

        form.Scope = form.Scopes[1];
        form.UpdateXaml = false;
        form.PreviewCommand.Execute(null);

        Assert.False(form.IsOpen);
        Assert.True(shown.IsCompleted);
        Assert.Equal(new TypeFileSyncRequest(TypeFileScope.CurrentFolder, @"C:\Shop\Models\Customer.cs", @"C:\Shop\Shop.csproj", UpdateXaml: false), await shown);
    }

    [Fact]
    public async Task WithoutAFileOnlyTheWholeSolutionCanBeChosenAndCancelSendsNothing()
    {
        var form = new TypeFileSyncViewModel();
        var shown = form.ShowAsync(null, null, null);
        Assert.Equal(TypeFileScope.Solution, form.Scope!.Scope);
        Assert.True(form.PreviewCommand.CanExecute(null));
        form.Scope = form.Scopes[0];
        Assert.Equal("Open a file first.", form.Error);
        Assert.False(form.PreviewCommand.CanExecute(null));
        form.CancelCommand.Execute(null);
        Assert.Null(await shown);

        // A XAML file has a folder and a project, but is no C# file to sync on its own.
        var again = form.ShowAsync(@"C:\Shop\Views\Main.xaml", null, null);
        Assert.False(form.Scopes[0].IsAvailable);
        Assert.True(form.Scopes[1].IsAvailable);
        form.CancelCommand.Execute(null);
        Assert.Null(await again);
    }

    [Fact]
    public async Task SyncOpensTheFormAndItsChoicesReachTheReview()
    {
        await using var test = new ShellTestContext();
        const string customer = "namespace Shop;\n\npublic class Customer { }\n";
        const string program = "namespace Shop;\n\npublic static class Program { public static Customer Make() => new(); }\n";
        await LoadAsync(test, ("Models/Customer.cs", customer), ("Program.cs", program));
        string model = Path.Combine(test.Root, "Models", "Customer.cs");
        await test.Shell.OpenDocumentAsync(model);

        Task operation = test.Shell.SyncNamespacesCommand.ExecuteAsync(null);
        await WaitForAsync(() => test.Shell.TypeFileSync.IsOpen);
        test.Shell.TypeFileSync.Scope = test.Shell.TypeFileSync.Scopes.Single(scope => scope.Scope == TypeFileScope.CurrentFile);
        test.Shell.TypeFileSync.PreviewCommand.Execute(null);
        await WaitForAsync(() => test.Shell.IsPreviewOpen);

        var paths = test.Shell.ChangeReview.Changes.Select(change => Path.GetFileName(change.Path)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["Customer.cs", "Program.cs"], paths);
        Assert.Equal(customer, await File.ReadAllTextAsync(model));
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await operation.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("namespace Shop.Models;\n\npublic class Customer { }\n", test.Store.Find(model)!.Content);
        Assert.StartsWith("using Shop.Models;", test.Store.Find(Path.Combine(test.Root, "Program.cs"))!.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellingTheFormSendsNothing()
    {
        await using var test = new ShellTestContext();
        await LoadAsync(test, ("Models/Customer.cs", "namespace Shop;\n\npublic class Customer { }\n"));
        Task operation = test.Shell.SyncNamespacesCommand.ExecuteAsync(null);
        await WaitForAsync(() => test.Shell.TypeFileSync.IsOpen);
        Assert.Equal(TypeFileScope.Solution, test.Shell.TypeFileSync.Scope!.Scope);
        test.Shell.TypeFileSync.CancelCommand.Execute(null);
        await operation.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(test.Shell.IsPreviewOpen);
    }

    [Fact]
    public async Task ANamespaceSyncWithNothingToDoSaysSo()
    {
        await using var test = new ShellTestContext();
        await LoadAsync(test, ("Models/Customer.cs", "namespace Shop.Models;\n\npublic class Customer { }\n"));
        await test.Shell.SyncNamespacesWithAsync(new TypeFileSyncRequest(TypeFileScope.Solution, null, null));
        Assert.False(test.Shell.IsPreviewOpen);
        Assert.Equal("Every file in scope already declares the namespace of its folder.", test.Shell.Status);
    }
}
