using WpfStudio.Core.UiTestRecord;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Core.Tests.UiTestRecord;

/// <summary>Writing a recording as a test: each step kind, escaping, the password placeholder, both drivers and the three test frameworks.</summary>
public sealed class UiTestRecordCodeTests
{
    private static readonly UiTestRecordWindow Main = new("Shop", "MainWindow");

    private static UiTestRecordLocator Id(string id, string type = "Button") => new(UiTestRecordLocatorKinds.AutomationId, UiTestRecordStrengths.Strong, id, type);

    private static UiTestRecordStep Step(string kind, UiTestRecordLocator target, string? value = null, string? elementType = null, int? index = null,
        bool itemByText = false, string? check = null, string? variable = null, UiTestRecordWindow? window = null) =>
        new(1, kind, target, elementType, value, index, itemByText, check, variable, window ?? Main);

    private static UiTestRecordCodeOptions Options(UiTestRecordDriver driver = UiTestRecordDriver.FlaUI,
        UiTestRecordTestFramework framework = UiTestRecordTestFramework.XUnit, int maximum = 0) =>
        new("Shop.Tests", "CheckoutTests", "SavesTheOrder", @"C:\src\Shop\bin\Debug\net8.0-windows\Shop.exe", driver, framework, "Shop", maximum);

    private static string Generate(UiTestRecordDriver driver, params UiTestRecordStep[] steps) =>
        UiTestRecordCodeGenerator.Generate(steps, Options(driver)).Text;

    [Fact]
    public void WritesEachStepKindAsCommentedFlaUICode()
    {
        string code = Generate(UiTestRecordDriver.FlaUI,
            Step(UiTestRecordKinds.Click, Id("SaveButton")),
            Step(UiTestRecordKinds.Type, Id("NameBox", "Edit"), "Ada"),
            Step(UiTestRecordKinds.Select, Id("ThemeCombo", "ComboBox"), "Dark", index: 1, itemByText: true),
            Step(UiTestRecordKinds.Select, Id("Orders", "DataGrid"), "Order 7", index: 6),
            Step(UiTestRecordKinds.Toggle, Id("AgreeCheck", "CheckBox"), "true"),
            Step(UiTestRecordKinds.Toggle, Id("AgreeCheck", "CheckBox"), "false"),
            Step(UiTestRecordKinds.Key, Id("NameBox", "Edit"), "Ctrl+Shift+S"),
            Step(UiTestRecordKinds.Key, new(UiTestRecordLocatorKinds.None, UiTestRecordStrengths.Weak), "F5"));

        Assert.Contains("// 1. Click button 'SaveButton', found by AutomationId SaveButton.", code);
        Assert.Contains("ClickElement(await FindAsync(window, cf => cf.ByAutomationId(\"SaveButton\"), \"button 'SaveButton'\"));", code);
        Assert.Contains("// 2. Type 'Ada' into 'NameBox'", code);
        Assert.Contains("SetText(await FindAsync(window, cf => cf.ByAutomationId(\"NameBox\"), \"text box 'NameBox'\"), \"Ada\");", code);
        Assert.Contains("await SelectItemAsync(await FindAsync(window, cf => cf.ByAutomationId(\"ThemeCombo\"), \"combo box 'ThemeCombo'\"), \"Dark\", 1);", code);
        // An item whose text is not what UI Automation reports is selected by its index.
        Assert.Contains("\"data grid 'Orders'\"), null, 6);", code);
        Assert.Contains("SetToggle(await FindAsync(window, cf => cf.ByAutomationId(\"AgreeCheck\"), \"check box 'AgreeCheck'\"), true);", code);
        Assert.Contains("\"check box 'AgreeCheck'\"), false);", code);
        Assert.Contains("FocusElement(await FindAsync(window, cf => cf.ByAutomationId(\"NameBox\"), \"text box 'NameBox'\"));", code);
        Assert.Contains("Press(VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.KEY_S);", code);
        Assert.Contains("Press(VirtualKeyShort.F5);", code);
        Assert.Contains("var window = await WindowAsync(\"Shop\", \"MainWindow\");", code);
        Assert.Contains("private const string AppPath = \"C:\\\\src\\\\Shop\\\\bin\\\\Debug\\\\net8.0-windows\\\\Shop.exe\";", code);
        Assert.Contains("[Fact]", code);
        Assert.Contains("public async Task SavesTheOrder()", code);
        Assert.Contains("using FlaUI.UIA3;", code);
        Assert.Contains("_app = global::FlaUI.Core.Application.Launch(AppPath);", code);
        Assert.Contains("await Task.Delay(PollInterval);", code);
        Assert.DoesNotContain("Thread.Sleep", code);
        Assert.DoesNotContain("System.Windows.Automation", code);
    }

    [Fact]
    public void WritesChecksAsPollingAssertsInEachTestFramework()
    {
        UiTestRecordStep[] checks =
        [
            Step(UiTestRecordKinds.Check, Id("Status", "Text"), "Saved", check: UiTestRecordChecks.TextEquals),
            Step(UiTestRecordKinds.Check, Id("SaveButton"), "false", check: UiTestRecordChecks.IsEnabled),
            Step(UiTestRecordKinds.Check, Id("Spinner", "ProgressBar"), "false", check: UiTestRecordChecks.IsVisible),
            Step(UiTestRecordKinds.Check, Id("AgreeCheck", "CheckBox"), "true", check: UiTestRecordChecks.IsChecked),
            Step(UiTestRecordKinds.Check, Id("Orders", "DataGrid"), "3", check: UiTestRecordChecks.ItemCount),
        ];

        string xunit = UiTestRecordCodeGenerator.Generate(checks, Options()).Text;
        Assert.Contains("var element1 = await FindAsync(window, cf => cf.ByAutomationId(\"Status\"), \"text 'Status'\");", xunit);
        Assert.Contains("Assert.Equal(\"Saved\", await WaitForAsync(() => TextOf(element1), text => text == \"Saved\"));", xunit);
        Assert.Contains("Assert.False(await WaitForAsync(() => element2.IsEnabled, enabled => !enabled));", xunit);
        // A hidden element leaves the tree, so the check looks it up on each try.
        Assert.Contains("Assert.False(await WaitForAsync(() => IsVisible(Find(window, cf => cf.ByAutomationId(\"Spinner\"))), visible => !visible));", xunit);
        Assert.Contains("Assert.True(await WaitForAsync(() => IsChecked(element4), isChecked => isChecked));", xunit);
        Assert.Contains("Assert.Equal(3, await WaitForAsync(() => ItemCount(element5), count => count == 3));", xunit);

        string nunit = UiTestRecordCodeGenerator.Generate(checks, Options(framework: UiTestRecordTestFramework.NUnit)).Text;
        Assert.Contains("using NUnit.Framework;", nunit);
        Assert.Contains("[TestFixture]", nunit);
        Assert.Contains("    [Test]", nunit);
        Assert.Contains("Assert.That(await WaitForAsync(() => TextOf(element1), text => text == \"Saved\"), Is.EqualTo(\"Saved\"));", nunit);
        Assert.Contains("Assert.That(await WaitForAsync(() => element2.IsEnabled, enabled => !enabled), Is.False);", nunit);
        Assert.DoesNotContain("[Fact]", nunit);

        string mstest = UiTestRecordCodeGenerator.Generate(checks, Options(framework: UiTestRecordTestFramework.MSTest)).Text;
        Assert.Contains("using Microsoft.VisualStudio.TestTools.UnitTesting;", mstest);
        Assert.Contains("[TestClass]", mstest);
        Assert.Contains("    [TestMethod]", mstest);
        Assert.Contains("Assert.AreEqual(\"Saved\", await WaitForAsync(() => TextOf(element1), text => text == \"Saved\"));", mstest);
        Assert.Contains("Assert.IsTrue(await WaitForAsync(() => IsChecked(element4), isChecked => isChecked));", mstest);
    }

    [Fact]
    public void WritesTheSameStepsWithSystemWindowsAutomation()
    {
        string code = Generate(UiTestRecordDriver.UiAutomation,
            Step(UiTestRecordKinds.Click, Id("SaveButton")),
            Step(UiTestRecordKinds.Click, new(UiTestRecordLocatorKinds.Text, UiTestRecordStrengths.Weak, "Cancel", "Button")),
            Step(UiTestRecordKinds.Key, Id("NameBox", "Edit"), "Ctrl+S"),
            Step(UiTestRecordKinds.Check, Id("SaveButton"), "true", check: UiTestRecordChecks.IsEnabled));

        Assert.Contains("using System.Windows.Automation;", code);
        Assert.Contains("ClickElement(await FindAsync(window, new PropertyCondition(AutomationElement.AutomationIdProperty, \"SaveButton\"), \"button 'SaveButton'\"));", code);
        Assert.Contains("new AndCondition(new PropertyCondition(AutomationElement.NameProperty, \"Cancel\"), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))", code);
        Assert.Contains("Press(0x11, 0x53);", code);
        Assert.Contains("Assert.True(await WaitForAsync(() => element4.Current.IsEnabled, enabled => enabled));", code);
        Assert.Contains("_app = Process.Start(new ProcessStartInfo(AppPath) { UseShellExecute = false })", code);
        Assert.Contains("private static extern void keybd_event(", code);
        Assert.Contains("private static extern bool SetCursorPos(", code);
        Assert.DoesNotContain("FlaUI.UIA3", code);
        Assert.DoesNotContain("Thread.Sleep", code);
    }

    [Fact]
    public void WritesOnlyTheHelpersTheStepsUse()
    {
        string code = Generate(UiTestRecordDriver.UiAutomation, Step(UiTestRecordKinds.Type, Id("NameBox", "Edit"), "Ada"));

        Assert.Contains("private static void SetText(", code);
        Assert.Contains("private static async Task<T> WaitForAsync<T>(", code);
        Assert.DoesNotContain("SelectItemAsync", code);
        Assert.DoesNotContain("keybd_event", code);
        Assert.DoesNotContain("using System.Runtime.InteropServices;", code);
        Assert.DoesNotContain("Secret(", code);
    }

    [Fact]
    public void EscapesQuotesBackslashesAndLineBreaksInTextAndComments()
    {
        string typed = "He said \"hi\"\\\r\nnext\tline\u2028end";
        string code = Generate(UiTestRecordDriver.FlaUI,
            Step(UiTestRecordKinds.Type, new(UiTestRecordLocatorKinds.AutomationName, UiTestRecordStrengths.Weak, "Note \"A\"\nB", "Edit"), typed));

        Assert.Contains("\"He said \\\"hi\\\"\\\\\\r\\nnext\\tline\\u2028end\"", code);
        Assert.Contains("cf.ByName(\"Note \\\"A\\\"\\nB\")", code);
        // No comment line is broken by the text: every line that starts a comment keeps it whole.
        foreach (string line in code.Split('\n'))
            Assert.DoesNotContain('\u2028', line);
        Assert.Equal("\"a\\u0001b\"", UiTestRecordCodeGenerator.Literal("a\u0001b"));
        Assert.Equal("\"\ud83d\ude00\"", UiTestRecordCodeGenerator.Literal("\ud83d\ude00"));
        Assert.Equal("\"\\uD83D\"", UiTestRecordCodeGenerator.Literal("\ud83d"));
        Assert.Equal("null", UiTestRecordCodeGenerator.Literal(null));
    }

    [Fact]
    public void FillsAPasswordFromTheNamedVariableAndNeverWritesItsText()
    {
        // Built from harmless parts so the test holds nothing that looks like a password.
        string typed = string.Concat("not", "-", "written");
        var secret = Step(UiTestRecordKinds.Secret, new(UiTestRecordLocatorKinds.Name, UiTestRecordStrengths.Strong, "PinBox", "Edit"), typed,
            "System.Windows.Controls.PasswordBox", variable: "SHOP_PIN");
        var unnamed = secret with { Variable = "1 bad name" };

        string code = Generate(UiTestRecordDriver.FlaUI, secret, unnamed);

        Assert.Contains("SetText(await FindAsync(window, cf => cf.ByAutomationId(\"PinBox\"), \"password box 'PinBox'\"), Secret(\"SHOP_PIN\"));", code);
        Assert.Contains("Secret(\"UITEST_PIN_BOX\")", code);
        Assert.Contains("// 1. Type the password from SHOP_PIN into 'PinBox'", code);
        Assert.Contains("Environment.GetEnvironmentVariable(variable)", code);
        Assert.DoesNotContain(typed, code);
    }

    [Fact]
    public void MarksWeakStepsSkipsStepsNothingFindsAndFollowsWindows()
    {
        var settings = new UiTestRecordWindow("Settings", null);
        var weak = new UiTestRecordLocator(UiTestRecordLocatorKinds.Path, UiTestRecordStrengths.Weak, null, "Button",
            [new("Pane", 0), new("Button", 2)], "A path of positions breaks when the window's layout changes.");
        var nothing = new UiTestRecordLocator(UiTestRecordLocatorKinds.None, UiTestRecordStrengths.Weak, null, "Custom");

        var result = UiTestRecordCodeGenerator.Generate(
        [
            Step(UiTestRecordKinds.Click, Id("OpenSettings")),
            Step(UiTestRecordKinds.WindowOpened, new(UiTestRecordLocatorKinds.None, UiTestRecordStrengths.Weak), window: settings),
            Step(UiTestRecordKinds.Click, weak, window: settings),
            Step(UiTestRecordKinds.Click, nothing, elementType: "Shop.Swatch", window: settings) with { Source = new("file:///C:/src/Shop/Views/Settings.xaml", 12, 5) },
            Step(UiTestRecordKinds.WindowClosed, new(UiTestRecordLocatorKinds.None, UiTestRecordStrengths.Weak), window: settings),
            Step(UiTestRecordKinds.Click, Id("SaveButton")),
        ], Options());
        string code = result.Text;

        Assert.Contains("window = await WindowAsync(\"Settings\", null);", code);
        Assert.Contains("ClickElement(await FindPathAsync(window, \"a button\", (ControlType.Pane, 0), (ControlType.Button, 2)));", code);
        Assert.Contains("// Weak: A path of positions breaks when the window's layout changes.", code);
        Assert.Contains("// Written in Settings.xaml, line 12.", code);
        Assert.Contains("// This step is not replayed: nothing identifies its element.", code);
        Assert.Contains("await GoneAsync(\"Settings\", null);", code);
        // Back in the main window after the dialog closed.
        Assert.Equal(2, code.Split("await WindowAsync(\"Shop\", \"MainWindow\")").Length - 1);
        Assert.Equal(6, result.StepsIncluded);
        Assert.Single(result.Notes);
        Assert.StartsWith("Step 4 is not replayed", result.Notes[0]);
    }

    [Fact]
    public void LeavesStepsOutFromTheEndToFitTheBudgetAndSaysSo()
    {
        var steps = Enumerable.Range(1, 40).Select(i => Step(UiTestRecordKinds.Type, Id("Field" + i, "Edit"), new string('x', 50))).ToArray();
        var full = UiTestRecordCodeGenerator.Generate(steps, Options());
        var cut = UiTestRecordCodeGenerator.Generate(steps, Options(maximum: full.Text.Length / 2));

        Assert.False(full.IsCut);
        Assert.True(cut.IsCut);
        Assert.True(cut.Text.Length <= full.Text.Length / 2);
        Assert.InRange(cut.StepsIncluded, 1, 39);
        Assert.Equal(40, cut.StepsTotal);
        Assert.Contains($"Steps {cut.StepsIncluded + 1} to 40 were left out", cut.Text);
        Assert.Contains(cut.Notes, note => note.Contains("were left out", StringComparison.Ordinal));
    }

    [Fact]
    public void RefusesABudgetTooSmallForTheTestClassItself()
    {
        UiTestRecordStep[] steps = [Step(UiTestRecordKinds.Click, Id("Save", "Button"))];
        var empty = UiTestRecordCodeGenerator.Generate([], Options());
        Assert.True(empty.Text.Length > 1000, $"The test class alone is {empty.Text.Length} characters; this test needs it to be over 1,000.");

        var refused = Assert.Throws<ArgumentException>(() => UiTestRecordCodeGenerator.Generate(steps, Options(maximum: 1000)));
        var match = System.Text.RegularExpressions.Regex.Match(refused.Message, @"Ask for at least ([\d,]+)\.$");
        Assert.True(match.Success, refused.Message);
        int needed = int.Parse(match.Groups[1].Value, System.Globalization.NumberStyles.AllowThousands, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(needed >= empty.Text.Length);
        // The budget it names is enough: the class, with the step left out and a note saying so.
        var bare = UiTestRecordCodeGenerator.Generate(steps, Options(maximum: needed));
        Assert.Equal(0, bare.StepsIncluded);
        Assert.True(bare.Text.Length <= needed);
        Assert.Throws<ArgumentException>(() => UiTestRecordCodeGenerator.Generate(steps, Options(maximum: needed - 1)));
    }

    [Fact]
    public void SkipsAKeyItCannotPressAndRefusesBadNames()
    {
        var result = UiTestRecordCodeGenerator.Generate([Step(UiTestRecordKinds.Key, Id("NameBox", "Edit"), "Ctrl+OemTilde")], Options());
        Assert.Contains("// This step is not replayed: the test cannot press Ctrl+OemTilde.", result.Text);
        Assert.Null(UiTestRecordCodeGenerator.ParseGesture("Ctrl+OemTilde"));
        Assert.Equal(3, UiTestRecordCodeGenerator.ParseGesture("Ctrl+Alt+F12")!.Count);

        Assert.Throws<ArgumentException>(() => UiTestRecordCodeGenerator.Generate([], Options() with { ClassName = "class" }));
        Assert.Throws<ArgumentException>(() => UiTestRecordCodeGenerator.Generate([], Options() with { MethodName = "CheckoutTests" }));
    }

    [Fact]
    public void NamesATextLocatorsControlTypeOnlyWhenBothDriversKnowIt()
    {
        string code = Generate(UiTestRecordDriver.FlaUI,
            Step(UiTestRecordKinds.Click, new(UiTestRecordLocatorKinds.Text, UiTestRecordStrengths.Weak, "Go", "AppBar")));

        Assert.Contains("cf => cf.ByName(\"Go\"), ", code);
        Assert.DoesNotContain("ControlType.AppBar", code);
    }
}
