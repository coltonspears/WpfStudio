using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using AvalonDock;
using AvalonDock.Layout;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.App.Views.Shell;
using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    private const string TestProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
            <PackageReference Include="xunit" Version="2.9.3" />
            <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
          </ItemGroup>
        </Project>
        """;

    private const string TestSource = """
        using Xunit;
        using Xunit.Abstractions;

        namespace Shop.Checkout;

        public class CartTests(ITestOutputHelper output)
        {
            [Fact]
            public void AddingAnItemRaisesTheTotal() { }

            [Fact]
            public void RemovingTheLastItemEmptiesTheCart()
            {
                output.WriteLine("cart has 1 item");
                Assert.Equal(0, 1);
            }

            [Theory]
            [InlineData(1, "EUR")]
            [InlineData(2, "USD")]
            public void APriceIsShownInItsCurrency(int amount, string currency) => Assert.True(amount == 1, currency);

            [Fact(Skip = "needs the payment server")]
            public void PayingClosesTheCart() { }
        }
        """;

    /// <summary>The Tests pane and the links above tests in the editor, with a real project that is found, built and run.</summary>
    private static async Task VerifyTestsPaneAsync(string root, string data, MainWindow window, DockingManager manager, ShellViewModel shell)
    {
        string shots = Path.Combine(root, "artifacts/screenshots"), folder = Path.Combine(data, "shop"), project = Path.Combine(folder, "Shop.Tests.csproj"), source = Path.Combine(folder, "CartTests.cs");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(project, TestProject);
        await File.WriteAllTextAsync(source, TestSource);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await shell.LoadWorkspaceAsync(project);
        await shell.OpenDocumentAsync(source);
        await Idle();
        var document = shell.ActiveDocument!;

        // The pane looks for tests once it is seen, and not before.
        Assert.Empty(shell.Tests.Projects);
        shell.ShowToolCommand.Execute(Workbenches.Tests);
        await UntilAsync(() => shell.Tests.Projects.Count > 0, "the project's tests");
        // The layout keeps a holder for the pane, which is built inside it the first time it is shown.
        var pane = Descendants<TestsPane>((DependencyObject)manager.Layout.Descendents().OfType<LayoutAnchorable>().Single(item => item.ContentId == Workbenches.Tests).Content).Single();
        Assert.True(pane.IsVisible);
        Assert.True(pane.ActualHeight > 180, $"The pane is only {pane.ActualHeight:N0} high");

        // The class and each test in view have their links in the editor. After the designer was open, only two tests are in view. Running through one fills the pane and says the outcome beside it.
        await UntilAsync(() => Links("Run test").Length >= 2 && Links("Run tests").Length == 1, "the links above the tests");
        document.RequestTest(document.CodeLenses.Single(entry => entry.Name == "CartTests"), debug: false);
        await UntilAsync(() => shell.Tests.IsRunning, "the run");
        await Idle();
        Screenshot(pane, Path.Combine(shots, "tests-running.png"));
        await UntilAsync(() => !shell.IsBusy, "the end of the run");
        await Idle();
        Assert.Equal("2 failed · 2 passed · 1 skipped", shell.Tests.Status);
        Assert.Single(Links("Passed"));
        Assert.True(Links("Failed").Length >= 2, "The class and its second test failed.");

        // The tree shows what is selected from elsewhere, and the details read like the failure they are for.
        var type = shell.Tests.Projects[0].Children[0];
        type.IsExpanded = true;
        await Idle();
        var failed = type.Children.Single(row => row.Name == "RemovingTheLastItemEmptiesTheCart");
        failed.IsSelected = true;
        Assert.Equal("skipped", type.Children.Single(row => row.Name == "PayingClosesTheCart").Summary);
        await Idle();
        Assert.Same(failed, shell.Tests.Selected);
        Assert.Contains(Descendants<TextBox>(pane), box => box.Text.StartsWith("Assert.Equal() Failure", StringComparison.Ordinal));
        Screenshot(pane, Path.Combine(shots, "tests-results.png"));
        Screenshot((FrameworkElement)window.Content, Path.Combine(shots, "tests-window.png"));

        // Following the failing line lands on it.
        var link = Descendants<TextBlock>(pane).SelectMany(block => block.Inlines.OfType<Hyperlink>()).First(item => item.IsEnabled);
        link.Command.Execute(link.CommandParameter);
        await UntilAsync(() => document.State.CaretLine == Array.FindIndex(TestSource.Split('\n'), text => text.Contains("Assert.Equal", StringComparison.Ordinal)) + 1, "the failing line");

        // Only the failures are left, and the pane says what there is once nothing is.
        shell.Tests.FailedOnly = true;
        await Idle();
        Assert.Equal(["RemovingTheLastItemEmptiesTheCart", "APriceIsShownInItsCurrency"], type.Children.Select(row => row.Name));
        shell.Tests.ClearFilterCommand.Execute(null);

        TextBlock[] Links(string text) => Descendants<EditorSurface>(window).Single(editor => ReferenceEquals(editor.ViewModel, document) && editor.IsVisible) is var editor
            ? Descendants<TextBlock>(editor.TextArea).Where(block => block.Text == text).ToArray() : [];
    }
}
