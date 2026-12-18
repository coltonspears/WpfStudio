using WpfStudio.Workspace.AppKeys;
using WpfStudio.Workspace.Xaml;
using WorkspaceDiagnostic = WpfStudio.Contracts.WorkspaceDiagnostic;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Each keyboard rule with markup it must report and markup it must leave alone: in Problems, which sees one file, and in the
/// keyboard map, which sees the project with its code.
/// </summary>
public sealed class AppKeysFindingTests
{
    private const string Ns = AppKeysScannerTests.Ns;
    private const string ViewPath = "C:/Shop/MainWindow.xaml";

    private static string Window(string body, string extra = "") => $"<Window x:Class=\"Shop.MainWindow\" {Ns}{extra}>{body}</Window>";
    private static string Bindings(string bindings) => $"<Window.InputBindings>{bindings}</Window.InputBindings>";

    /// <summary>What Problems shows for a window: the keyboard rules only.</summary>
    private static WorkspaceDiagnostic[] Problems(string text) =>
        [.. XamlInspections.Analyze(ViewPath, text).Where(issue => issue.Id.StartsWith("XAMLKEY", StringComparison.Ordinal))];

    private static string[] Ids(string text) => [.. Problems(text).Select(issue => issue.Id)];

    private static async Task<AppKeysFinding[]> MapAsync(string xaml, string? code = null)
    {
        var files = new Dictionary<string, string> { [ViewPath] = xaml };
        if (code is not null) files[ViewPath + ".cs"] = code;
        return [.. (await AppKeysScannerTests.MapAsync(files)).Findings];
    }

    // ------------------------------------------------------------------ XAMLKEY001

    [Fact]
    public void AGestureWpfRefusesIsAnErrorOnItsAttribute()
    {
        var text = Window(Bindings("<KeyBinding Gesture=\"Shift+A\" Command=\"{Binding SelectCommand}\" />"));
        var issue = Assert.Single(Problems(text));

        Assert.Equal((AppKeysRules.Refused, "Error"), (issue.Id, issue.Severity));
        Assert.Equal("Gesture=\"Shift+A\"", text.Substring(issue.Start, issue.Length));
        Assert.Contains("NotSupportedException", issue.Message, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Shift+A", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Ctrl+Shift+A")]
    [InlineData("F2")]
    [InlineData("NumPad5")]
    [InlineData("Delete")]
    public void AGestureWpfAcceptsIsNotReported(string gesture) => Assert.Empty(Ids(Window(Bindings($"<KeyBinding Gesture=\"{gesture}\" Command=\"{{Binding Go}}\" />"))));

    [Fact]
    public async Task AGestureACodeConstructorRefusesIsAnError()
    {
        const string code = """
            using System.Windows.Input;
            namespace Shop;
            public partial class MainWindow
            {
                void Bind()
                {
                    InputBindings.Add(new KeyBinding(SelectCommand, new KeyGesture(Key.A, ModifierKeys.Shift)));
                    InputBindings.Add(new KeyBinding(SelectCommand, Key.D1, ModifierKeys.None));
                    InputBindings.Add(new KeyBinding(SelectCommand, Key.B, ModifierKeys.Control));
                }
            }
            """;
        var findings = await MapAsync(Window(""), code);

        Assert.Equal([("Shift+A", 7), ("1", 8)], findings.Where(finding => finding.Id == AppKeysRules.Refused).Select(finding => (finding.GestureText, finding.Line)));
        Assert.All(findings.Where(finding => finding.Id == AppKeysRules.Refused), finding => Assert.Equal(ViewPath, finding.RootKey));
    }

    // ------------------------------------------------------------------ XAMLKEY002

    [Theory]
    [InlineData("<KeyBinding Gesture=\"Ctrl+Sft+S\" />", "Error", "\"Sft\" is not a modifier")]
    [InlineData("<KeyBinding Key=\"Foo\" />", "Error", "\"Foo\" is not a key WPF knows")]
    [InlineData("<KeyBinding Key=\"S\" Modifiers=\"Super\" />", "Error", "\"Super\" is not a modifier")]
    [InlineData("<KeyBinding><KeyBinding.Gesture>Ctrl+Sft+S</KeyBinding.Gesture></KeyBinding>", "Error", "\"Sft\" is not a modifier")]
    [InlineData("<MouseBinding MouseAction=\"Tap\" />", "Error", "\"Tap\" is not a mouse action")]
    [InlineData("<MouseBinding Gesture=\"Ctrl+Tap\" />", "Error", "\"Tap\" is not a mouse action")]
    [InlineData("<KeyBinding Gesture=\"Ctrl++\" />", "Warning", "names no key")]
    [InlineData("<KeyBinding Modifiers=\"Ctrl\" Command=\"{Binding Go}\" />", "Warning", "has no key")]
    public void AGestureWpfCannotReadIsReported(string binding, string severity, string why)
    {
        var issue = Assert.Single(Problems(Window(Bindings(binding))));

        Assert.Equal((AppKeysRules.Unreadable, severity), (issue.Id, issue.Severity));
        Assert.Contains(why, issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<KeyBinding Gesture=\"Ctrl+OemPlus\" />")]
    [InlineData("<KeyBinding Gesture=\"Ctrl+Plus\" />")]
    [InlineData("<KeyBinding Key=\"{Binding Key}\" />")]
    [InlineData("<MouseBinding MouseAction=\"LeftDoubleClick\" />")]
    [InlineData("<MouseBinding Gesture=\"Shift+WheelClick\" />")]
    public void AGestureWpfCanReadIsNotReported(string binding) => Assert.Empty(Ids(Window(Bindings(binding))));

    // ------------------------------------------------------------------ XAMLKEY009

    [Fact]
    public void ALetterSetThroughKeyWithoutAModifierIsAWarningNotAnError()
    {
        // WPF builds the gesture of KeyBinding.Key and KeyBinding.Modifiers without KeyGesture.IsValid, so this loads.
        var issue = Assert.Single(Problems(Window(Bindings("<KeyBinding Key=\"A\" Command=\"{Binding Add}\" />"))));

        Assert.Equal((AppKeysRules.TypingKey, "Warning"), (issue.Id, issue.Severity));
        Assert.Contains("plain typing", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<KeyBinding Key=\"A\" Modifiers=\"Ctrl\" />")]
    [InlineData("<KeyBinding Key=\"F2\" />")]
    [InlineData("<KeyBinding Key=\"Delete\" />")]
    [InlineData("<KeyBinding Key=\"A\" Modifiers=\"Alt+Shift\" />")]
    public void AKeyWithAModifierOrNoTextIsNotReported(string binding) => Assert.Empty(Ids(Window(Bindings(binding))));

    // ------------------------------------------------------------------ XAMLKEY003

    [Fact]
    public void AGestureBoundTwiceInOneInputBindingsIsReported()
    {
        var issue = Assert.Single(Problems(Window(Bindings("<KeyBinding Gesture=\"Ctrl+S\" Command=\"{Binding Save}\" /><KeyBinding Gesture=\"ctrl+s\" Command=\"{Binding SaveAll}\" />"))));

        Assert.Equal((AppKeysRules.BoundTwice, "Warning"), (issue.Id, issue.Severity));
        Assert.Contains("same InputBindings", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AGestureBoundOnTwoElementsOfOneWindowIsReported()
    {
        var text = Window(Bindings("<KeyBinding Gesture=\"Ctrl+S\" Command=\"{Binding Save}\" />")
            + "<Grid><Grid.InputBindings><KeyBinding Gesture=\"Ctrl+S\" Command=\"{Binding Open}\" /></Grid.InputBindings></Grid>");
        var issue = Assert.Single(Problems(text));

        Assert.Equal(AppKeysRules.BoundTwice, issue.Id);
        Assert.Contains("depends on where the focus is", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<KeyBinding Gesture=\"Ctrl+S\" Command=\"{Binding Save}\" /><KeyBinding Gesture=\"Ctrl+Shift+S\" Command=\"{Binding Save}\" />", "")]
    [InlineData("<KeyBinding Gesture=\"Ctrl+S\" Command=\"{Binding Save}\" />", "<Grid><Grid.InputBindings><KeyBinding Gesture=\"Ctrl+S\" Command=\"{Binding Save}\" /></Grid.InputBindings></Grid>")]
    [InlineData("<MouseBinding Gesture=\"Ctrl+LeftClick\" /><KeyBinding Gesture=\"Ctrl+L\" />", "")]
    public void DifferentGesturesOrTheSameCommandAreNotReported(string bindings, string body) => Assert.Empty(Ids(Window(Bindings(bindings) + body)));

    [Fact]
    public async Task AGestureBoundInMarkupAndAgainInCodeIsReportedInTheMap()
    {
        const string code = """
            using System.Windows.Input;
            namespace Shop;
            public partial class MainWindow
            {
                public MainWindow() => InputBindings.Add(new KeyBinding(OpenCommand, Key.O, ModifierKeys.Control));
            }
            """;
        var findings = await MapAsync(Window(Bindings("<KeyBinding Gesture=\"Ctrl+O\" Command=\"{Binding Open}\" />")), code);

        var finding = Assert.Single(findings, finding => finding.Id == AppKeysRules.BoundTwice);
        Assert.Contains("same InputBindings", finding.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ XAMLKEY004

    private static string PrintMenu(string gesture = "Ctrl+P") =>
        $"<Menu><MenuItem Header=\"_File\"><MenuItem Header=\"_Print\" Command=\"{{Binding PrintCommand}}\" InputGestureText=\"{gesture}\" /></MenuItem></Menu>";

    [Fact]
    public async Task AMenuTextNothingBindsIsReportedInTheMapOnly()
    {
        var text = Window(PrintMenu());
        var finding = Assert.Single(await MapAsync(text), finding => finding.Id == AppKeysRules.TextOnly);

        Assert.Equal("Warning", finding.Severity);
        Assert.Contains("the text only shows", finding.Message, StringComparison.Ordinal);
        Assert.Contains("Ctrl+P", finding.Hint, StringComparison.Ordinal);
        // Problems sees one file, not the code that may bind it.
        Assert.Empty(Ids(text));
    }

    [Fact]
    public async Task AMenuTextBoundInMarkupOrCodeIsNotReported()
    {
        Assert.DoesNotContain(await MapAsync(Window(Bindings("<KeyBinding Gesture=\"Ctrl+P\" Command=\"{Binding PrintCommand}\" />") + PrintMenu())),
            finding => finding.Id is AppKeysRules.TextOnly or AppKeysRules.Contradicts);
        const string code = """
            using System.Windows.Input;
            namespace Shop;
            public partial class MainWindow
            {
                public MainWindow() => InputBindings.Add(new KeyBinding(PrintCommand, Key.P, ModifierKeys.Control));
            }
            """;
        Assert.DoesNotContain(await MapAsync(Window(PrintMenu()), code), finding => finding.Id is AppKeysRules.TextOnly or AppKeysRules.Contradicts);
        // A chord is text WPF cannot bind at all; it is left alone.
        Assert.DoesNotContain(await MapAsync(Window(PrintMenu("Ctrl+K, Ctrl+P"))), finding => finding.Id == AppKeysRules.TextOnly);
    }

    [Fact]
    public async Task AMenuTextInAWindowThatHandlesKeysItselfIsOnlyInformation()
    {
        var finding = Assert.Single(await MapAsync(Window(PrintMenu(), " KeyDown=\"OnKeyDown\"")), finding => finding.Id == AppKeysRules.TextOnly);

        Assert.Equal("Info", finding.Severity);
        Assert.Contains("KeyDown handler", finding.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ XAMLKEY005

    [Fact]
    public void AMenuTextThatContradictsItsCommandsGestureIsReported()
    {
        var issue = Assert.Single(Problems(Window("<Menu><MenuItem Header=\"_Edit\"><MenuItem Header=\"_Copy\" Command=\"Copy\" InputGestureText=\"Ctrl+Shift+C\" /></MenuItem></Menu>")));

        Assert.Equal((AppKeysRules.Contradicts, "Warning"), (issue.Id, issue.Severity));
        Assert.Contains("ApplicationCommands.Copy has Ctrl+C or Ctrl+Insert", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMenuTextWhoseGestureRunsAnotherCommandIsReported()
    {
        var text = Window(Bindings("<KeyBinding Gesture=\"Ctrl+S\" Command=\"{Binding OpenCommand}\" />")
            + "<Menu><MenuItem Header=\"_File\"><MenuItem Header=\"_Save\" Command=\"{Binding SaveCommand}\" InputGestureText=\"Ctrl+S\" /></MenuItem></Menu>");
        var issue = Assert.Single(Problems(text));

        Assert.Equal(AppKeysRules.Contradicts, issue.Id);
        Assert.Contains("Ctrl+S runs OpenCommand, not SaveCommand", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "Command=\"Copy\" InputGestureText=\"Ctrl+C\"")]
    [InlineData("", "Command=\"ApplicationCommands.Copy\" InputGestureText=\"Ctrl+Insert\"")]
    [InlineData("", "Command=\"EditingCommands.ToggleBold\" InputGestureText=\"Ctrl+B\"")]
    [InlineData("<KeyBinding Gesture=\"Ctrl+S\" Command=\"{Binding SaveCommand}\" />", "Command=\"{Binding SaveCommand}\" InputGestureText=\"Ctrl+S\"")]
    [InlineData("<KeyBinding Gesture=\"Ctrl+Shift+C\" Command=\"Copy\" />", "Command=\"Copy\" InputGestureText=\"Ctrl+Shift+C\"")]
    public void AMenuTextThatMatchesIsNotReported(string bindings, string item) =>
        Assert.Empty(Ids(Window(Bindings(bindings) + $"<Menu><MenuItem Header=\"_Edit\"><MenuItem Header=\"_Item\" {item} /></MenuItem></Menu>")));

    // ------------------------------------------------------------------ XAMLKEY007

    [Theory]
    [InlineData("Ctrl+Z", "<TextBox />", "undoes typing")]
    [InlineData("Ctrl+A", "<ListBox />", "selects all items")]
    [InlineData("F4", "<ComboBox />", "opens the list")]
    [InlineData("Ctrl+Z", "<ComboBox IsEditable=\"True\" />", "undoes typing")]
    [InlineData("Ctrl+B", "<RichTextBox />", "makes text bold")]
    public void AWindowBindingAControlHandlesFirstIsReported(string gesture, string control, string does)
    {
        var issue = Assert.Single(Problems(Window(Bindings($"<KeyBinding Gesture=\"{gesture}\" Command=\"{{Binding Go}}\" />") + $"<StackPanel>{control}</StackPanel>")));

        Assert.Equal((AppKeysRules.Shadowed, "Warning"), (issue.Id, issue.Severity));
        Assert.Contains(does, issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Window.InputBindings><KeyBinding Gesture=\"Ctrl+Shift+Z\" /></Window.InputBindings><TextBox />")]
    [InlineData("<Window.InputBindings><KeyBinding Gesture=\"Ctrl+Z\" /></Window.InputBindings><ComboBox />")]
    [InlineData("<Window.InputBindings><KeyBinding Gesture=\"Ctrl+Z\" /></Window.InputBindings><Button />")]
    [InlineData("<StackPanel><TextBox><TextBox.InputBindings><KeyBinding Gesture=\"Ctrl+Z\" /></TextBox.InputBindings></TextBox></StackPanel>")]
    [InlineData("<StackPanel><Grid><Grid.InputBindings><KeyBinding Gesture=\"Ctrl+Z\" /></Grid.InputBindings></Grid><TextBox /></StackPanel>")]
    public void ABindingNoControlInsideHandlesIsNotReported(string body) => Assert.Empty(Ids(Window(body)));

    // ------------------------------------------------------------------ XAMLKEY008

    [Fact]
    public void ATopLevelMenuItemWithoutAnAccessKeyIsInformation()
    {
        var text = Window("<Menu><MenuItem Header=\"File\" /></Menu>");
        var issue = Assert.Single(Problems(text));

        Assert.Equal((AppKeysRules.NoMenuAccessKey, "Info"), (issue.Id, issue.Severity));
        Assert.Equal("Header=\"File\"", text.Substring(issue.Start, issue.Length));
        Assert.Contains("_File", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<Menu><MenuItem Header=\"_File\"><MenuItem Header=\"Open\" /></MenuItem></Menu>")]
    [InlineData("<Menu><MenuItem Header=\"{Binding Title}\" /></Menu>")]
    [InlineData("<Menu><MenuItem><MenuItem.Header><AccessText>_View</AccessText></MenuItem.Header></MenuItem></Menu>")]
    [InlineData("<Grid><Grid.ContextMenu><ContextMenu><MenuItem Header=\"Copy\" /></ContextMenu></Grid.ContextMenu></Grid>")]
    public void MenuItemsThatNeedNoAccessKeyAreNotReported(string body) => Assert.Empty(Ids(Window(body)));

    // ------------------------------------------------------------------ WSA005 in the map

    [Fact]
    public async Task TwoEqualAccessKeysInOneWindowAreReportedInTheMap()
    {
        var text = Window("<StackPanel><Button Content=\"_Save\" /><Button Content=\"_Send\" /></StackPanel>");
        var finding = Assert.Single(await MapAsync(text), finding => finding.Id == AppKeysRules.DuplicateAccessKey);

        Assert.Contains("Alt+S is also the access key of the button \"Save\" on line 1", finding.Message, StringComparison.Ordinal);
        // Problems has this rule among the accessibility checks already.
        Assert.Empty(Ids(text));
    }

    [Theory]
    [InlineData("<Menu><MenuItem Header=\"_File\"><MenuItem Header=\"_Save\" /></MenuItem><MenuItem Header=\"_Edit\"><MenuItem Header=\"_Select\" /></MenuItem></Menu>")]
    [InlineData("<StackPanel><Button Content=\"_Save\" /><Button Content=\"Save__All\" /></StackPanel>")]
    public async Task AccessKeysInDifferentScopesOrDoubledUnderscoresAreNotReported(string body) =>
        Assert.DoesNotContain(await MapAsync(Window(body)), finding => finding.Id == AppKeysRules.DuplicateAccessKey);
}
