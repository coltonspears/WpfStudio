using WpfStudio.Contracts;
using WpfStudio.Core.UiTestRecord;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Inspection.UiTestRecord;

namespace WpfStudio.Core.Tests.UiTestRecord;

/// <summary>
/// The recorder's plain parts: which locator it prefers, when a step is weak, how keystrokes become one typing step, the names it
/// checks and proposes, the test projects it offers, and what a step says in the list.
/// </summary>
public sealed class UiTestRecordStepTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wpfstudio-uitest-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static UiTestRecordStep Typing(string kind = UiTestRecordKinds.Type) =>
        new(0, kind, new(UiTestRecordLocatorKinds.AutomationId, UiTestRecordStrengths.Strong, "NameBox", "Edit"));

    private static UiTestRecordStep Click(string id = "SaveButton") =>
        new(0, UiTestRecordKinds.Click, new(UiTestRecordLocatorKinds.AutomationId, UiTestRecordStrengths.Strong, id, "Button"));

    [Fact]
    public void PrefersAutomationIdThenXNameThenAutomationNameThenTextThenPath()
    {
        int pathReads = 0;
        IReadOnlyList<UiTestRecordPathPart> Path()
        {
            pathReads++;
            return [new("Pane", 0), new("Button", 1)];
        }

        var id = UiTestRecordLocatorChooser.Choose(new("Button", "SaveButton", "SaveCommand", "Save", "Save"), Path);
        var name = UiTestRecordLocatorChooser.Choose(new("Button", null, "SaveCommand", "Save", "Save"), Path);
        var automationName = UiTestRecordLocatorChooser.Choose(new("Button", " ", null, "Save", "Save it"), Path);
        var text = UiTestRecordLocatorChooser.Choose(new("Button", null, null, null, " Save "), Path);
        Assert.Equal(0, pathReads);
        var path = UiTestRecordLocatorChooser.Choose(new("Button"), Path);
        var none = UiTestRecordLocatorChooser.Choose(new("Custom"), () => null);

        Assert.Equal<(string, string, string?)>((UiTestRecordLocatorKinds.AutomationId, UiTestRecordStrengths.Strong, "SaveButton"), (id.Kind, id.Strength, id.Value));
        Assert.Equal<(string, string, string?)>((UiTestRecordLocatorKinds.Name, UiTestRecordStrengths.Strong, "SaveCommand"), (name.Kind, name.Strength, name.Value));
        Assert.Equal<(string, string, string?)>((UiTestRecordLocatorKinds.AutomationName, UiTestRecordStrengths.Weak, "Save"), (automationName.Kind, automationName.Strength, automationName.Value));
        Assert.Equal<(string, string, string?)>((UiTestRecordLocatorKinds.Text, UiTestRecordStrengths.Weak, "Save"), (text.Kind, text.Strength, text.Value));
        Assert.Equal("Button", text.ControlType);
        Assert.Equal(UiTestRecordLocatorKinds.Path, path.Kind);
        Assert.Equal(UiTestRecordStrengths.Weak, path.Strength);
        Assert.Equal(2, path.Path!.Count);
        Assert.Equal(1, pathReads);
        Assert.Equal(UiTestRecordLocatorKinds.None, none.Kind);
        Assert.All(new[] { id, name, automationName, text, path, none }, locator => Assert.True(UiTestRecordProtocol.IsValid(locator)));
        Assert.True(UiTestRecordProtocol.IsStrong(id));
        Assert.False(UiTestRecordProtocol.IsStrong(text));
        Assert.NotNull(text.Note);
    }

    [Fact]
    public void CallsANamedElementFromATemplateWeakAndSkipsTextNoTestCouldMatch()
    {
        var templated = UiTestRecordLocatorChooser.Choose(new("Button", "DeleteButton", IsFromTemplate: true), () => null);
        Assert.Equal(UiTestRecordLocatorKinds.AutomationId, templated.Kind);
        Assert.Equal(UiTestRecordStrengths.Weak, templated.Strength);
        Assert.Contains("template", templated.Note, StringComparison.Ordinal);

        var multiline = UiTestRecordLocatorChooser.Choose(new("Text", VisibleText: "First line\nSecond line"), () => null);
        var long_ = UiTestRecordLocatorChooser.Choose(new("Text", VisibleText: new string('a', UiTestRecordLocatorChooser.MaximumTextLocator + 1)), () => null);
        Assert.Equal(UiTestRecordLocatorKinds.None, multiline.Kind);
        Assert.Equal(UiTestRecordLocatorKinds.None, long_.Kind);

        Assert.Equal("Save", UiTestRecordLocatorChooser.WithoutAccessKey("_Save"));
        Assert.Equal("Save_as", UiTestRecordLocatorChooser.WithoutAccessKey("Save__as"));
        Assert.Equal("Save as_x", UiTestRecordLocatorChooser.WithoutAccessKey("_Save as_x"));
        Assert.Equal("Plain", UiTestRecordLocatorChooser.WithoutAccessKey("Plain"));
    }

    [Fact]
    public void CoalescesKeystrokesIntoOneStepCompletedWhenAnotherStepStarts()
    {
        var buffer = new UiTestRecordStepBuffer(100);
        object field = new();

        Assert.Empty(buffer.Typed(field, Typing()));
        Assert.Empty(buffer.Typed(field, Typing()));
        Assert.Empty(buffer.Typed(field, Typing()));
        Assert.Equal(1, buffer.Count);
        // A typing step holds back what comes after it until its text is read.
        Assert.Empty(buffer.TakeReady());

        var ended = buffer.Add(Click());
        Assert.Same(field, Assert.Single(ended));
        Assert.Empty(buffer.TakeReady());

        buffer.Complete(field, "Ada");
        var ready = buffer.TakeReady();
        Assert.Equal(2, ready.Count);
        Assert.Equal<(long, string, string?)>((1L, UiTestRecordKinds.Type, "Ada"), (ready[0].Sequence, ready[0].Kind, ready[0].Value));
        Assert.Equal((2L, UiTestRecordKinds.Click), (ready[1].Sequence, ready[1].Kind));
        Assert.Empty(buffer.TakeReady());
    }

    [Fact]
    public void EndsTypingWhenTheFieldLosesFocusAndStartsANewStepWhenTypingResumes()
    {
        var buffer = new UiTestRecordStepBuffer(100);
        object name = new(), city = new();

        buffer.Typed(name, Typing());
        Assert.Same(name, Assert.Single(buffer.FocusLeft(name)));
        Assert.Empty(buffer.FocusLeft(city));
        buffer.Complete(name, "Ada");
        buffer.Typed(city, Typing());
        Assert.Empty(buffer.FocusLeft(name));
        // Typing into another field ends the first; going back to it starts a second step.
        Assert.Same(city, Assert.Single(buffer.Typed(name, Typing())));
        buffer.Complete(city, "Paris");
        // A stray read for a field still being typed into changes nothing.
        buffer.Complete(name, "early");
        Assert.Same(name, Assert.Single(buffer.EndAll()));
        buffer.Complete(name, "Ada Lovelace");

        Assert.Equal(new string?[] { "Ada", "Paris", "Ada Lovelace" }, buffer.TakeReady().Select(step => step.Value));
    }

    [Fact]
    public void CompletesAPasswordStepWithoutReadingAnything()
    {
        var buffer = new UiTestRecordStepBuffer(100);
        object pin = new();

        buffer.Typed(pin, Typing(UiTestRecordKinds.Secret) with { Variable = "UITEST_PIN" });
        // The password field is not returned for reading.
        Assert.Empty(buffer.Add(Click()));

        var ready = buffer.TakeReady();
        Assert.Equal(2, ready.Count);
        Assert.Equal(UiTestRecordKinds.Secret, ready[0].Kind);
        Assert.Null(ready[0].Value);
        Assert.Equal("UITEST_PIN", ready[0].Variable);
    }

    [Fact]
    public void StopsAtTheCapCutsLongTextAndPublishesInBatches()
    {
        var buffer = new UiTestRecordStepBuffer(3);
        for (int i = 0; i < 5; i++) buffer.Add(Click("B" + i));
        Assert.Equal(3, buffer.Count);
        Assert.True(buffer.CapReached);
        Assert.Equal(2, buffer.TakeReady(2).Count);
        Assert.Single(buffer.TakeReady(2));

        var tooMany = new UiTestRecordStepBuffer(int.MaxValue);
        Assert.Equal(UiTestRecordProtocol.MaximumSteps, tooMany.Maximum);

        var text = new UiTestRecordStepBuffer(10);
        object field = new();
        text.Typed(field, Typing());
        text.EndAll();
        text.Complete(field, new string('x', UiTestRecordProtocol.MaximumTextLength + 10));
        var step = Assert.Single(text.TakeReady());
        Assert.Equal(UiTestRecordProtocol.MaximumTextLength, step.Value!.Length);
        Assert.Contains("first", step.Note, StringComparison.Ordinal);
        Assert.True(UiTestRecordProtocol.IsValid(step));
    }

    [Fact]
    public void RefusesMalformedSteps()
    {
        var good = Click() with { Sequence = 1 };
        Assert.True(UiTestRecordProtocol.IsValid(good));
        Assert.False(UiTestRecordProtocol.IsValid((UiTestRecordStep?)null));
        Assert.False(UiTestRecordProtocol.IsValid(good with { Sequence = 0 }));
        Assert.False(UiTestRecordProtocol.IsValid(good with { Kind = "drag" }));
        Assert.False(UiTestRecordProtocol.IsValid(good with { Kind = UiTestRecordKinds.Check }));
        Assert.False(UiTestRecordProtocol.IsValid(good with { Value = new string('x', UiTestRecordProtocol.MaximumTextLength + 2) }));
        Assert.False(UiTestRecordProtocol.IsValid(good with { Target = good.Target with { Kind = UiTestRecordLocatorKinds.AutomationId, Value = null } }));
        Assert.False(UiTestRecordProtocol.IsValid(good with { Target = good.Target with { Strength = "medium" } }));
        Assert.False(UiTestRecordProtocol.IsValid(good with { Source = new("", 1, 1) }));
    }

    [Theory]
    [InlineData("SavesTheOrder", null)]
    [InlineData("_private2", null)]
    [InlineData("Ünïcode", null)]
    [InlineData("", "Enter")]
    [InlineData("1Order", "must start")]
    [InlineData("Saves order", "cannot be part")]
    [InlineData("Saves-order", "cannot be part")]
    [InlineData("class", "keyword")]
    [InlineData("record", "keyword")]
    [InlineData("Timeout", "helper")]
    [InlineData("WaitForAsync", "helper")]
    [InlineData("Assert", "hide")]
    [InlineData("Process", "hide")]
    public void ChecksClassAndMethodNamesAsCSharpIdentifiers(string name, string? problem)
    {
        string? found = UiTestRecordNames.IdentifierProblem(name, "class name");
        if (problem is null) Assert.Null(found);
        else Assert.Contains(problem, found, StringComparison.Ordinal);
    }

    [Fact]
    public void RefusesAMethodNamedLikeItsClassAndTooLongNames()
    {
        Assert.NotNull(UiTestRecordNames.NamesProblem("OrderTests", "OrderTests"));
        Assert.Null(UiTestRecordNames.NamesProblem("OrderTests", "SavesTheOrder"));
        Assert.NotNull(UiTestRecordNames.IdentifierProblem(new string('a', UiTestRecordNames.MaximumIdentifier + 1), "method name"));
        Assert.NotNull(UiTestRecordNames.IdentifierProblem(" Leading", "method name"));
    }

    [Fact]
    public void FindsATypeDeclaredInSourceButNotALongerName()
    {
        Assert.True(UiTestRecordNames.DeclaresType("namespace A;\npublic sealed partial class OrderTests\n{\n}", "OrderTests"));
        Assert.True(UiTestRecordNames.DeclaresType("record OrderTests(int Id);", "OrderTests"));
        Assert.True(UiTestRecordNames.DeclaresType("record struct OrderTests;", "OrderTests"));
        Assert.False(UiTestRecordNames.DeclaresType("class OrderTestsBase { }", "OrderTests"));
        Assert.False(UiTestRecordNames.DeclaresType("var x = new OrderTests();", "OrderTests"));
    }

    [Fact]
    public void ProposesAnAutomationIdFromTheTextAndTypeAndAVariableFromTheField()
    {
        Assert.Equal("SaveButton", UiTestRecordNames.ProposeAutomationId("System.Windows.Controls.Button", "_Save"));
        Assert.Equal("SaveAsButton", UiTestRecordNames.ProposeAutomationId("Button", "Save as…"));
        Assert.Equal("SaveButton2", UiTestRecordNames.ProposeAutomationId("Button", "Save", ["SaveButton", "Other"]));
        Assert.Equal("TextBox", UiTestRecordNames.ProposeAutomationId("System.Windows.Controls.TextBox", null));
        Assert.Equal("ListItem7", UiTestRecordNames.ProposeAutomationId("ListItem", "7"));
        Assert.Equal("OkButton", UiTestRecordNames.ProposeAutomationId("Button", "OkButton"));
        Assert.Equal("Element", UiTestRecordNames.ProposeAutomationId(null, "…"));

        Assert.Equal("UITEST_PIN_BOX", UiTestRecordNames.ProposeVariable("PinBox"));
        Assert.Equal("UITEST_SECRET", UiTestRecordNames.ProposeVariable(null));
        Assert.Null(UiTestRecordNames.VariableProblem("UITEST_PIN_BOX"));
        Assert.NotNull(UiTestRecordNames.VariableProblem("1PIN"));
        Assert.NotNull(UiTestRecordNames.VariableProblem("PIN BOX"));
        Assert.NotNull(UiTestRecordNames.VariableProblem(""));

        Assert.Equal("My_App.Tests", UiTestRecordNames.Namespace("My App.Tests"));
        Assert.Equal("_1Tests", UiTestRecordNames.Namespace("1Tests"));
        Assert.Equal("UiTests", UiTestRecordNames.Namespace(" . "));
        Assert.Equal("Shop.Process_.Tests", UiTestRecordNames.Namespace("Shop.Process.Tests"));
        Assert.Equal("Shop.FlaUI.Tests", UiTestRecordNames.Namespace("Shop.FlaUI.Tests"));
    }

    [Fact]
    public void DescribesATestProjectFromItsPackagesAndProjectFile()
    {
        var xunit = Project("Shop.Tests", [new("Package", "xunit", "2.9.3"), new("Package", "FlaUI.UIA3", "5.0.0")], "net8.0-windows");
        var described = UiTestRecordTestProjects.Describe(xunit, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseWPF>true</UseWPF><RootNamespace>Shop.UiTests</RootNamespace></PropertyGroup></Project>");
        Assert.NotNull(described);
        Assert.Equal(UiTestRecordTestFramework.XUnit, described.Framework);
        Assert.True(described.ReferencesFlaUI);
        Assert.True(described.HasWindowsDesktop);
        Assert.Equal("Shop.UiTests", described.Namespace);

        var nunit = UiTestRecordTestProjects.Describe(Project("Shop.NUnit", [], "net8.0"),
            "<Project><ItemGroup><PackageReference Include=\"NUnit\" Version=\"4.2.2\" /></ItemGroup></Project>");
        Assert.Equal(UiTestRecordTestFramework.NUnit, nunit!.Framework);
        Assert.False(nunit.ReferencesFlaUI);
        Assert.False(nunit.HasWindowsDesktop);
        Assert.Equal("Shop.NUnit", nunit.Namespace);

        var mstest = UiTestRecordTestProjects.Describe(Project("Shop.MSTest", [], "net9.0"), "<Project Sdk=\"MSTest.Sdk/3.6.4\"></Project>");
        Assert.Equal(UiTestRecordTestFramework.MSTest, mstest!.Framework);

        Assert.Null(UiTestRecordTestProjects.Describe(Project("Shop", [new("Package", "Serilog")], "net8.0-windows"), "<Project />"));
        Assert.Null(UiTestRecordTestProjects.Describe(Project("Shop", [], "net8.0"), null));
    }

    [Fact]
    public void PointsAtTheAppsProgramAndRefusesAClassThatIsAlreadyThere()
    {
        Assert.Equal(System.IO.Path.Combine("bin", "Shop.exe"),
            UiTestRecordTestProjects.AppPath(Project("Shop", [], "net8.0-windows") with { OutputPath = System.IO.Path.Combine("bin", "Shop.dll") }));
        Assert.Null(UiTestRecordTestProjects.AppPath(Project("Shop", [], "net8.0-windows") with { OutputPath = null }));

        string existing = System.IO.Path.Combine(_root, "OrderTests.cs");
        File.WriteAllText(existing, "// kept");
        Assert.Contains("already exists", UiTestRecordTestProjects.ClassProblem("OrderTests", existing, []), StringComparison.Ordinal);
        Assert.Contains("already declares", UiTestRecordTestProjects.ClassProblem("CartTests", System.IO.Path.Combine(_root, "CartTests.cs"),
            [(System.IO.Path.Combine(_root, "Other.cs"), "public class CartTests { }")]), StringComparison.Ordinal);
        Assert.Null(UiTestRecordTestProjects.ClassProblem("NewTests", System.IO.Path.Combine(_root, "NewTests.cs"), [("x.cs", "class Other { }")]));
        Assert.Equal("// kept", File.ReadAllText(existing));
    }

    [Fact]
    public void DescribesEachStepForTheList()
    {
        var save = new UiTestRecordLocator(UiTestRecordLocatorKinds.Text, UiTestRecordStrengths.Weak, "Save", "Button");
        var name = new UiTestRecordLocator(UiTestRecordLocatorKinds.AutomationId, UiTestRecordStrengths.Strong, "NameBox", "Edit");
        var theme = new UiTestRecordLocator(UiTestRecordLocatorKinds.Name, UiTestRecordStrengths.Strong, "ThemeCombo", "ComboBox");
        var unnamed = new UiTestRecordLocator(UiTestRecordLocatorKinds.Path, UiTestRecordStrengths.Weak, null, "Edit", [new("Edit", 0)]);

        Assert.Equal("Click button 'Save'", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.Click, save)));
        Assert.Equal("Type 'Ada' into 'NameBox'", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.Type, name, Value: "Ada")));
        Assert.Equal("Type 'Ada' into a text box", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.Type, unnamed, Value: "Ada")));
        Assert.Equal("Select 'Dark' in 'ThemeCombo'", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.Select, theme, Value: "Dark")));
        Assert.Equal("Select item 3 in 'ThemeCombo'", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.Select, theme, Index: 2)));
        Assert.Equal("Check 'NameBox'", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.Toggle, name, Value: "true")));
        Assert.Equal("Press Ctrl+S in 'NameBox'", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.Key, name, Value: "Ctrl+S")));
        Assert.Equal("Window 'Settings' opens", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.WindowOpened,
            new(UiTestRecordLocatorKinds.None, UiTestRecordStrengths.Weak), Window: new("Settings", null))));
        Assert.Equal("Check that the text of 'NameBox' is 'Ada'", UiTestRecordDescriptions.Describe(new(1, UiTestRecordKinds.Check, name, Value: "Ada", Check: UiTestRecordChecks.TextEquals)));
        Assert.Equal("'line one line two'", UiTestRecordDescriptions.Quote("line one\nline two"));
        Assert.EndsWith("…'", UiTestRecordDescriptions.Quote(new string('a', 200)));
        Assert.Contains("Visible text", UiTestRecordDescriptions.Locator(UiTestRecordLocatorChooser.Choose(new("Button", VisibleText: "Save"), () => null)), StringComparison.Ordinal);
    }

    private static WorkspaceProject Project(string name, IReadOnlyList<ProjectDependency> dependencies, string framework) =>
        new(name, name, System.IO.Path.Combine("src", name, name + ".csproj"), framework, null, false, [], name, Dependencies: dependencies);
}
