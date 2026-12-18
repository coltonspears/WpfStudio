using WpfStudio.App.Features.XamlLocalise;
using WpfStudio.Core.Resx;

namespace WpfStudio.Shell.Tests;

/// <summary>"Find XAML text to move to resources" in the shell, against a project, a .resx and a view in a temporary folder.</summary>
public sealed class XamlLocaliseViewModelTests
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
          <data name="Common_Save" xml:space="preserve">
            <value>Save all</value>
          </data>
        </root>
        """;

    private const string ViewText = """
        <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <StackPanel>
            <TextBlock Text="Your orders" />
            <Button x:Name="SaveButton" Content="Save all" />
            <Button>Cancel the order</Button>
            <ComboBoxItem>Red apples</ComboBoxItem>
            <MenuItem Header="Print" InputGestureText="Ctrl+P" />
            <TextBlock Text="{Binding Total}" />
          </StackPanel>
        </UserControl>
        """;

    private static ResxClassOptions Options(bool isPublic) => new("Shop.Localization", "Strings", "Shop.Localization.Strings", isPublic);

    private sealed record Fixture(string Resx, string Designer, string View);

    private static async Task<Fixture> CreateFixtureAsync(ShellTestContext test, bool publicClass = true)
    {
        await test.CreateFileAsync("Shop/Shop.csproj", ProjectText);
        var resx = Path.GetFullPath(await test.CreateFileAsync("Shop/Localization/Strings.resx", ResxText));
        var designer = Path.GetFullPath(await test.CreateFileAsync("Shop/Localization/Strings.Designer.cs", ResxClassGenerator.Generate(ResxFile.Parse(ResxText).Entries, Options(publicClass))));
        var view = Path.GetFullPath(await test.CreateFileAsync("Shop/Views/Checkout.xaml", ViewText));
        return new(resx, designer, view);
    }

    /// <summary>Opens the view, runs the command and waits for the scan.</summary>
    private static async Task<XamlLocaliseViewModel> ScanAsync(ShellTestContext test, Fixture fixture)
    {
        await test.Shell.OpenDocumentAsync(fixture.View);
        await test.Shell.FindXamlTextForResourcesCommand.ExecuteAsync(null);
        var model = test.Shell.XamlLocalise;
        await WaitUntilAsync(() => model.HasResults && !model.IsScanning, "the scan");
        return model;
    }

    private static XamlLocaliseRowViewModel Row(XamlLocaliseViewModel model, string text) => model.Rows.Single(row => row.Finding.Text == text);

    [Fact]
    public Task TheScanListsTheActiveFilesTextsWithNamesAndTicks() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test);
        var model = await ScanAsync(test, fixture);

        Assert.True(model.IsOpen);
        Assert.Equal("This file (Checkout.xaml)", model.Scope!.Display);
        Assert.Equal(["Your orders", "Save all", "Cancel the order", "Red apples", "Print", "Ctrl+P"], model.Rows.Select(row => row.Finding.Text));
        Assert.Equal(["YourOrders", "Common_Save", "CancelTheOrder", "", "Print", "CtrlP"], model.Rows.Select(row => row.Key));
        Assert.Equal([true, true, true, false, true, false], model.Rows.Select(row => row.IsTicked));
        Assert.True(Row(model, "Save all").UsesExisting);
        Assert.False(Row(model, "Red apples").CanMove);
        Assert.Contains("ComboBoxItem", Row(model, "Red apples").Reason);
        Assert.Equal("Checkout.xaml:3", Row(model, "Your orders").Location);
        Assert.Equal("6 texts in 1 file · 4 ticked · 1 uses an existing key · 1 needs a hand", model.Summary);
        Assert.Equal("", model.ApplyError);
        Assert.True(model.ApplyCommand.CanExecute(null));
    });

    [Fact]
    public Task TheTargetIsTheResxWithAPublicClass() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test);
        var model = await ScanAsync(test, fixture);
        var target = Assert.Single(model.Targets);
        Assert.Equal(fixture.Resx, target.ResxPath);
        Assert.True(target.IsAvailable);
        Assert.Same(target, model.Target);
        Assert.Equal("", model.TargetMessage);
    });

    [Fact]
    public Task AnInternalClassIsListedButCannotTakeTheTexts() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test, publicClass: false);
        var model = await ScanAsync(test, fixture);
        var target = Assert.Single(model.Targets);
        Assert.False(target.IsAvailable);
        Assert.Contains("{x:Static} needs a public class", target.Unavailable);
        Assert.Equal(target.Unavailable, model.TargetMessage);
        Assert.Equal(target.Unavailable, model.ApplyError);
        Assert.False(model.ApplyCommand.CanExecute(null));
    });

    [Fact]
    public Task WithoutAResxThereIsNothingToApply() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        await test.CreateFileAsync("Shop/Shop.csproj", ProjectText);
        var view = Path.GetFullPath(await test.CreateFileAsync("Shop/Views/Checkout.xaml", ViewText));
        var model = await ScanAsync(test, new Fixture("", "", view));
        Assert.Empty(model.Targets);
        Assert.Contains("Create strongly typed class", model.TargetMessage);
        Assert.Equal("Choose the .resx the texts go to.", model.ApplyError);
        Assert.False(model.ApplyCommand.CanExecute(null));
    });

    [Fact]
    public Task TypedNamesAreCheckedWithTheMessagesOfMoveToResource() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var model = await ScanAsync(test, await CreateFixtureAsync(test));
        var row = Row(model, "Your orders");

        row.Key = "class";
        Assert.Equal("class is a C# keyword.", row.KeyError);
        Assert.Equal("1 name needs fixing.", model.ApplyError);
        Assert.False(model.ApplyCommand.CanExecute(null));

        row.Key = "Greeting";
        Assert.Equal("Greeting is already a resource.", row.KeyError);

        row.Key = "CancelTheOrder";
        Assert.Equal("CancelTheOrder is also the name of \"Cancel the order\" in this list. Give one of them another name.", row.KeyError);

        row.Key = "Orders_Title";
        Assert.Equal("", row.KeyError);
        Assert.Equal("", model.ApplyError);

        // Unticking a row takes its name out of the checks.
        row.Key = "CancelTheOrder";
        Row(model, "Cancel the order").IsTicked = false;
        Assert.Equal("", row.KeyError);
    });

    [Fact]
    public Task ANameTheResxHoldsIsUsedOnlyForTheSameText() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var model = await ScanAsync(test, await CreateFixtureAsync(test));
        var orders = Row(model, "Your orders");
        orders.Key = "Common_Save";
        Assert.Equal("Common_Save is already a resource.", orders.KeyError);
        Assert.False(orders.UsesExisting);

        var save = Row(model, "Save all");
        save.Key = "SaveAll";
        Assert.False(save.UsesExisting);
        Assert.Equal("", save.KeyError);
        save.Key = "Common_Save";
        Assert.True(save.UsesExisting);
        Assert.Equal("", save.KeyError);
    });

    [Fact]
    public Task TickButtonsActOnTheRowsTheFilterShows() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var model = await ScanAsync(test, await CreateFixtureAsync(test));
        model.TickNoneCommand.Execute(null);
        Assert.All(model.Rows, row => Assert.False(row.IsTicked));
        Assert.Equal("Tick the texts to move.", model.ApplyError);

        model.Filter = "order";
        await WaitUntilAsync(() => model.VisibleRows.Count == 2, "the filter");
        model.TickAllCommand.Execute(null);
        Assert.Equal(["Your orders", "Cancel the order"], model.Rows.Where(row => row.IsTicked).Select(row => row.Finding.Text));

        model.Filter = "";
        await WaitUntilAsync(() => model.VisibleRows.Count == 6, "the filter");
        model.TickAllCommand.Execute(null);
        Assert.False(Row(model, "Red apples").IsTicked);
        Assert.True(Row(model, "Ctrl+P").IsTicked);
        model.TickSuggestedCommand.Execute(null);
        Assert.False(Row(model, "Ctrl+P").IsTicked);
        Assert.StartsWith("6 texts in 1 file · 4 ticked", model.Summary);
    });

    [Fact]
    public Task ApplyShowsOneReviewAndDecliningItChangesNothing() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test);
        var model = await ScanAsync(test, fixture);
        var view = test.Store.Find(fixture.View)!;
        var before = view.Content;

        var apply = model.ApplyCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => test.Shell.IsPreviewOpen, "the change review");
        Assert.Equal([fixture.Resx, fixture.Designer, fixture.View], test.Shell.ChangeReview.Changes.Select(change => Path.GetFullPath(change.Path)));
        test.Shell.ChangeReview.CancelCommand.Execute(null);
        await apply.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(before, view.Content);
        Assert.False(test.Store.Find(fixture.Resx)?.IsDirty ?? false);
        Assert.False(test.Store.Find(fixture.Designer)?.IsDirty ?? false);
        Assert.True(model.IsOpen);
        Assert.False(model.IsOutOfDate);
    });

    [Fact]
    public Task AcceptingTheReviewMovesTheTickedTexts() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test);
        var model = await ScanAsync(test, fixture);

        var apply = model.ApplyCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => test.Shell.IsPreviewOpen, "the change review");
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await apply.WaitAsync(TimeSpan.FromSeconds(10));

        var view = test.Store.Find(fixture.View)!.Content;
        Assert.Contains("xmlns:p=\"clr-namespace:Shop.Localization\"", view);
        Assert.Contains("<TextBlock Text=\"{x:Static p:Strings.YourOrders}\" />", view);
        Assert.Contains("<Button x:Name=\"SaveButton\" Content=\"{x:Static p:Strings.Common_Save}\" />", view);
        Assert.Contains("<Button Content=\"{x:Static p:Strings.CancelTheOrder}\" />", view);
        Assert.Contains("<ComboBoxItem>Red apples</ComboBoxItem>", view);
        Assert.Contains("InputGestureText=\"Ctrl+P\"", view);
        var resx = ResxFile.Parse(test.Store.Find(fixture.Resx)!.Content);
        Assert.Equal(["Greeting", "Common_Save", "YourOrders", "CancelTheOrder", "Print"], resx.Entries.Select(entry => entry.Name));
        Assert.Equal("Cancel the order", resx.Find("CancelTheOrder")!.Value);
        Assert.Contains("public static string YourOrders", test.Store.Find(fixture.Designer)!.Content);
        Assert.False(model.IsOpen);
        Assert.True(model.IsOutOfDate);
    });

    [Fact]
    public Task AFileChangedSinceTheScanMakesTheListOutOfDate() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test);
        var model = await ScanAsync(test, fixture);
        model.CloseCommand.Execute(null);
        var view = test.Store.Find(fixture.View)!;
        view.Content = view.Content.Replace("Your orders", "Your past orders");

        await test.Shell.FindXamlTextForResourcesCommand.ExecuteAsync(null);
        Assert.True(model.IsOpen);
        Assert.True(model.IsOutOfDate);
        Assert.Equal("A file changed since the scan. Scan again.", model.ApplyError);
        Assert.Contains(model.Rows, row => row.Finding.Text == "Your orders");

        await model.RescanCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => !model.IsScanning, "the scan");
        Assert.False(model.IsOutOfDate);
        Assert.Contains(model.Rows, row => row.Finding.Text == "Your past orders");
        Assert.Equal("", model.ApplyError);
    });

    [Fact]
    public Task ResultsStayWhenTheOverlayOpensAgainOnUnchangedFiles() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var model = await ScanAsync(test, await CreateFixtureAsync(test));
        Row(model, "Your orders").Key = "Orders_Title";
        model.CloseCommand.Execute(null);
        Assert.False(model.IsOpen);

        await test.Shell.FindXamlTextForResourcesCommand.ExecuteAsync(null);
        Assert.True(model.IsOpen);
        Assert.False(model.IsOutOfDate);
        Assert.Equal("Orders_Title", Row(model, "Your orders").Key);
    });

    [Fact]
    public Task ReopeningAfterTheResxChangedChecksTheNamesAgainstIt() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test);
        var model = await ScanAsync(test, fixture);
        Assert.True(Row(model, "Save all").UsesExisting);
        model.CloseCommand.Execute(null);
        await File.WriteAllTextAsync(fixture.Resx, ResxText.Replace("<value>Save all</value>", "<value>Save everything</value>"));

        await test.Shell.FindXamlTextForResourcesCommand.ExecuteAsync(null);
        Assert.True(model.IsOpen);
        Assert.False(model.IsOutOfDate);
        var save = Row(model, "Save all");
        Assert.False(save.UsesExisting);
        Assert.NotEqual("Common_Save", save.Key);
        Assert.Equal("Save everything", model.Target!.Neutral.Find("Common_Save")!.Value);
        Assert.Equal("", model.ApplyError);
    });

    [Fact]
    public Task MovingChecksTheResxAgainWhenEveryNameIsReused() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test);
        var model = await ScanAsync(test, fixture);
        model.TickNoneCommand.Execute(null);
        Row(model, "Save all").IsTicked = true;
        Assert.True(Row(model, "Save all").UsesExisting);
        // The entry the row would reuse is deleted while the list is open.
        await File.WriteAllTextAsync(fixture.Resx, System.Text.RegularExpressions.Regex.Replace(ResxText, @"\s*<data name=""Common_Save"".*?</data>", "", System.Text.RegularExpressions.RegexOptions.Singleline));
        Assert.DoesNotContain("Common_Save", await File.ReadAllTextAsync(fixture.Resx));

        await model.ApplyCommand.ExecuteAsync(null);
        Assert.False(test.Shell.IsPreviewOpen);
        Assert.Contains("changed since the scan", model.Progress);
        Assert.False(Row(model, "Save all").UsesExisting);
        Assert.True(model.IsOpen);

        // Moving again adds the entry the reference needs.
        var apply = model.ApplyCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => test.Shell.IsPreviewOpen, "the change review");
        var resx = test.Shell.ChangeReview.Changes.Single(change => Path.GetFullPath(change.Path) == fixture.Resx);
        Assert.Equal("Save all", ResxFile.Parse(resx.After).Find(Row(model, "Save all").Key)!.Value);
        test.Shell.ChangeReview.CancelCommand.Execute(null);
        await apply.WaitAsync(TimeSpan.FromSeconds(10));
    });

    [Fact]
    public Task OneKeyForIdenticalTextCanBeTurnedOff() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        await test.CreateFileAsync("Shop/Shop.csproj", ProjectText);
        var resx = Path.GetFullPath(await test.CreateFileAsync("Shop/Localization/Strings.resx", ResxText));
        await test.CreateFileAsync("Shop/Localization/Strings.Designer.cs", ResxClassGenerator.Generate(ResxFile.Parse(ResxText).Entries, Options(true)));
        var view = Path.GetFullPath(await test.CreateFileAsync("Shop/Views/Twice.xaml",
            "<StackPanel xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\n  <Button Content=\"Open file\" />\n  <MenuItem Header=\"Open file\" />\n</StackPanel>"));
        var model = await ScanAsync(test, new Fixture(resx, "", view));
        Assert.Equal(["OpenFile", "OpenFile"], model.Rows.Select(row => row.Key));
        Assert.Equal("", model.ApplyError);

        model.ShareIdenticalKeys = false;
        Assert.Equal(["OpenFile", "OpenFile2"], model.Rows.Select(row => row.Key));

        // Typing a name while sharing gives every row with that text the name.
        model.ShareIdenticalKeys = true;
        model.Rows[0].Key = "OpenTheFile";
        Assert.Equal(["OpenTheFile", "OpenTheFile"], model.Rows.Select(row => row.Key));
        Assert.Equal("", model.ApplyError);
    });

    [Fact]
    public Task GoingToARowClosesTheOverlayAndOpensThePlace() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var fixture = await CreateFixtureAsync(test);
        var model = await ScanAsync(test, fixture);
        await model.GoToCommand.ExecuteAsync(Row(model, "Cancel the order"));
        Assert.False(model.IsOpen);
        var editor = test.Shell.ActiveDocument!;
        Assert.Equal(fixture.View, Path.GetFullPath(editor.State.Path));
        Assert.Equal(editor.State.Content.IndexOf("Cancel the order", StringComparison.Ordinal), editor.State.CaretOffset);
    });

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        for (int i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition(), "Timed out waiting for " + what + ".");
    }
}
