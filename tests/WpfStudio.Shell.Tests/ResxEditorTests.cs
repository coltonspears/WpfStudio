using WpfStudio.App.Features.Resources;
using WpfStudio.Core.Resx;

namespace WpfStudio.Shell.Tests;

/// <summary>The .resx table, its strongly typed class and "Move to resource" in the shell, against files in a temporary folder.</summary>
public sealed class ResxEditorTests
{
    private const string ProjectText = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <TargetFramework>net10.0-windows</TargetFramework>\r\n    <RootNamespace>Shop</RootNamespace>\r\n  </PropertyGroup>\r\n</Project>\r\n";

    private const string ResxText = """
        <?xml version="1.0" encoding="utf-8"?>
        <root>
          <resheader name="resmimetype">
            <value>text/microsoft-resx</value>
          </resheader>
          <data name="Greeting" xml:space="preserve">
            <value>Hello</value>
          </data>
          <data name="Farewell" xml:space="preserve">
            <value>Goodbye</value>
          </data>
        </root>
        """;

    private static readonly ResxClassOptions Options = new("Shop.Localization", "Strings", "Shop.Localization.Strings", IsPublic: false);

    [Fact]
    public Task TableEditChangesTheDocumentTextAndUndoRestoresIt() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (resx, _) = await CreateFixtureAsync(test);
        var table = await OpenTableAsync(test, resx);
        var document = test.Store.Find(resx)!;
        var original = document.Content;

        Assert.True(await table.SetValueAsync("Greeting", "", "Hi there"));
        Assert.Contains("<value>Hi there</value>", document.Content);
        Assert.DoesNotContain("<value>Hello</value>", document.Content);
        Assert.True(document.IsDirty);

        table.UndoCommand.Execute(null);
        Assert.Equal(original, document.Content);
        table.RedoCommand.Execute(null);
        Assert.Contains("<value>Hi there</value>", document.Content);
    });

    [Fact]
    public Task AddingALanguageCreatesAnEmptyCultureFileAndAColumn() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (resx, _) = await CreateFixtureAsync(test);
        var table = await OpenTableAsync(test, resx);

        table.AddLanguageCommand.Execute(null);
        table.NewLanguage = "fr";
        await table.AcceptLanguageCommand.ExecuteAsync(null);

        // Accepting reads the family before it returns. The refresh that the new tab schedules 100 ms later must not take the
        // column away again; ResxTableRefreshTests makes that refresh finish last every time.
        Assert.Contains(table.Columns, column => column.Culture == "fr");
        var french = Path.Combine(Path.GetDirectoryName(resx)!, "Strings.fr.resx");
        var document = test.Store.Find(french);
        Assert.NotNull(document);
        var parsed = ResxFile.Parse(document.Content);
        Assert.Empty(parsed.Entries);
        Assert.Contains("text/microsoft-resx", document.Content);

        Assert.True(await table.SetValueAsync("Greeting", "fr", "Bonjour"));
        Assert.Equal("Bonjour", ResxFile.Parse(document.Content).Find("Greeting")!.Value);
    });

    [Fact]
    public Task SavingTheResxRegeneratesTheStronglyTypedClass() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (resx, designer) = await CreateFixtureAsync(test);
        var table = await OpenTableAsync(test, resx);

        Assert.True(await table.SetValueAsync("Greeting", "", "Welcome"));
        await test.Shell.SaveCommand.ExecuteAsync(null);

        await WaitUntilAsync(() => Reads(designer, "Looks up a localized string similar to Welcome."), "the regenerated class");
        var expected = ResxClassGenerator.Generate(ResxFile.Parse(await File.ReadAllTextAsync(resx)).Entries, Options);
        Assert.Equal(expected, ReadWhileReplaced(designer));
    });

    [Fact]
    public Task SavingTheResxShowsAHandEditedClassForReviewAndKeepsItWhenDeclined() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (resx, designer) = await CreateFixtureAsync(test);
        var handEdited = (await File.ReadAllTextAsync(designer)).Replace("    }\r\n}", "        internal static string Greet(object name) => string.Format(Greeting, name);\r\n    }\r\n}");
        await File.WriteAllTextAsync(designer, handEdited);
        var table = await OpenTableAsync(test, resx);

        Assert.True(await table.SetValueAsync("Greeting", "", "Welcome"));
        await test.Shell.SaveCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => test.Shell.IsPreviewOpen, "the change review");
        Assert.Equal(designer, Assert.Single(test.Shell.ChangeReview.Changes).Path);
        test.Shell.ChangeReview.CancelCommand.Execute(null);

        await Task.Delay(200);
        Assert.Equal(handEdited, await File.ReadAllTextAsync(designer));
        Assert.Null(test.Store.Find(designer));
    });

    [Fact]
    public Task MovingACSharpStringToAResourceAddsTheKeyAndUsesTheProperty() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (resx, designer) = await CreateFixtureAsync(test);
        var source = Path.GetFullPath(await test.CreateFileAsync("Shop/Views/Banner.cs", "namespace Shop.Views;\r\n\r\npublic static class Banner\r\n{\r\n    public static string Title => \"Spring sale\";\r\n}\r\n"));
        await test.Shell.OpenDocumentAsync(source);
        var editor = test.Shell.ActiveDocument!;
        editor.State.CaretOffset = editor.State.Content.IndexOf("Spring", StringComparison.Ordinal);
        Assert.True(editor.CanMoveStringAt(editor.State.CaretOffset));

        var move = test.Shell.MoveToResourceCommand.ExecuteAsync(null);
        var form = test.Shell.ResxEditing.MoveToResource;
        await WaitUntilAsync(() => form.IsOpen, "the form");
        Assert.Equal(resx, form.Target!.ResxPath);
        Assert.Equal("SpringSale", form.Key);
        form.AcceptCommand.Execute(null);
        await WaitUntilAsync(() => test.Shell.IsPreviewOpen, "the change review");
        Assert.Equal([resx, designer, source], test.Shell.ChangeReview.Changes.Select(change => change.Path));
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await move.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("Strings.SpringSale", test.Store.Find(source)!.Content);
        Assert.Contains("using Shop.Localization;", test.Store.Find(source)!.Content);
        Assert.Equal("Spring sale", ResxFile.Parse(test.Store.Find(resx)!.Content).Find("SpringSale")!.Value);
        Assert.Contains("internal static string SpringSale", test.Store.Find(designer)!.Content);
    });

    private static async Task<(string Resx, string Designer)> CreateFixtureAsync(ShellTestContext test)
    {
        await test.CreateFileAsync("Shop/Shop.csproj", ProjectText);
        var resx = Path.GetFullPath(await test.CreateFileAsync("Shop/Localization/Strings.resx", ResxText));
        var designer = Path.GetFullPath(await test.CreateFileAsync("Shop/Localization/Strings.Designer.cs", ResxClassGenerator.Generate(ResxFile.Parse(ResxText).Entries, Options)));
        return (resx, designer);
    }

    private static async Task<ResxTableViewModel> OpenTableAsync(ShellTestContext test, string resx)
    {
        await test.Shell.OpenDocumentAsync(resx);
        var editor = test.Shell.ActiveDocument!;
        Assert.True(editor.IsResx);
        Assert.True(editor.ShowsResxTable);
        var table = Assert.IsType<ResxTableViewModel>(editor.ResxTable);
        await table.RefreshAsync();
        Assert.Equal(["Greeting", "Farewell"], table.Rows.Select(row => row.Name));
        return table;
    }

    /// <summary>The save that writes the class is still running: a read that meets the writer means "not yet", not a failure.</summary>
    private static bool Reads(string path, string text)
    {
        try { return ReadWhileReplaced(path).Contains(text, StringComparison.Ordinal); }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// Reads a file that the app may be replacing at this moment. <see cref="File.ReadAllText(string)"/> does not share the file's
    /// deletion, so it fails on such a file, and while it holds the file it makes the app's replace fail instead.
    /// </summary>
    private static string ReadWhileReplaced(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        for (int i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition(), "Timed out waiting for " + what + ".");
    }
}
