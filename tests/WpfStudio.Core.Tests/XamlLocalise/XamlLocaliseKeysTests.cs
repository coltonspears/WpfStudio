using WpfStudio.Core.Resx;
using WpfStudio.Core.Wpf.XamlLocalise;

namespace WpfStudio.Core.Tests.XamlLocalise;

/// <summary>The names suggested for moved XAML texts, sharing and reuse of names, and the checks on a typed name.</summary>
public sealed class XamlLocaliseKeysTests
{
    private static IReadOnlyList<XamlLocaliseFinding> Find(string body) =>
        XamlLocaliseScanner.Scan("View.xaml", XamlLocaliseScannerTests.Markup(body)).Findings;

    private static IReadOnlyList<ResxEntry> Entries(params (string Name, string Value)[] entries)
    {
        var text = "<root>\n</root>\n";
        foreach (var (name, value) in entries) text = ResxEdits.Add(ResxFile.Parse(text), name, value);
        return ResxFile.Parse(text).Entries;
    }

    /// <summary>The suggested names; "-" for a text that cannot move.</summary>
    private static string[] Keys(string body, IReadOnlyList<ResxEntry> existing, bool share = true) =>
        XamlLocaliseKeys.Suggest(Find(body), existing, share).Select(key => key?.Key ?? "-").ToArray();

    [Fact]
    public void ANamedElementGivesNameAndProperty() =>
        Assert.Equal(["SaveButton_Content"], Keys("<Button x:Name=\"SaveButton\" Content=\"Save all\" />", []));

    [Fact]
    public void ANamedElementsTextGivesTheContentProperty() =>
        Assert.Equal(["Greeting_Text"], Keys("<TextBlock x:Name=\"Greeting\">Hello there</TextBlock>", []));

    [Fact]
    public void AnAttachedPropertyIsWrittenWithUnderscores() =>
        Assert.Equal(["SaveButton_AutomationProperties_Name"], Keys("<Button x:Name=\"SaveButton\" AutomationProperties.Name=\"Save all\" />", []));

    [Fact]
    public void WithoutANameTheTextsFirstWordsAreUsed() =>
        Assert.Equal(["SaveAllFiles", "OpenTheProjectFromDisk"], Keys("<StackPanel><Button Content=\"Save all files\" /><Button Content=\"Open the project from disk now, please\" /></StackPanel>", []));

    [Fact]
    public void ANameThatCannotBeAnIdentifierFallsBackToTheText() =>
        Assert.Equal(["SaveAll"], Keys("<Button Name=\"save-button\" Content=\"Save all\" />", []));

    [Fact]
    public void ASuggestionIsUniqueAgainstTheTarget() =>
        Assert.Equal(["SaveAll2"], Keys("<Button Content=\"Save all\" />", Entries(("SaveAll", "Something else"))));

    [Fact]
    public void UniquenessIgnoresCase() =>
        Assert.Equal(["SaveAll2"], Keys("<Button Content=\"Save all\" />", Entries(("saveall", "Something else"))));

    [Fact]
    public void ANameBasedSuggestionIsNumberedToo() =>
        Assert.Equal(["SaveButton_Content2"], Keys("<Button x:Name=\"SaveButton\" Content=\"Save all\" />", Entries(("SaveButton_Content", "Other"))));

    [Fact]
    public void IdenticalTextsShareOneNameByDefault() =>
        Assert.Equal(["SaveAll", "SaveAll"], Keys("<StackPanel><Button Content=\"Save all\" /><MenuItem Header=\"Save all\" /></StackPanel>", []));

    [Fact]
    public void WithoutSharingIdenticalTextsGetTheirOwnNames() =>
        Assert.Equal(["SaveAll", "SaveAll2"], Keys("<StackPanel><Button Content=\"Save all\" /><MenuItem Header=\"Save all\" /></StackPanel>", [], share: false));

    [Fact]
    public void TextsThatDifferOnlyInCaseDoNotShare() =>
        Assert.Equal(["SaveAll", "SaveAll2"], Keys("<StackPanel><Button Content=\"Save all\" /><Button Content=\"save all\" /></StackPanel>", []));

    [Fact]
    public void ATextTheTargetHoldsUsesItsExistingName()
    {
        var keys = XamlLocaliseKeys.Suggest(Find("<Button Content=\"Save all\" />"), Entries(("Common_Save", "Save all")), true);
        Assert.Equal(new XamlLocaliseKey("Common_Save", true), keys[0]);
    }

    [Fact]
    public void AnExistingNameIsUsedEvenWithoutSharing()
    {
        var keys = XamlLocaliseKeys.Suggest(Find("<StackPanel><Button Content=\"Save all\" /><Button Content=\"Save all\" /></StackPanel>"), Entries(("Common_Save", "Save all")), false);
        Assert.All(keys, key => Assert.Equal(new XamlLocaliseKey("Common_Save", true), key));
    }

    [Fact]
    public void AnExistingNameMustHoldTheTextCharacterForCharacter() =>
        Assert.Equal(["SaveAll"], Keys("<Button Content=\"Save all\" />", Entries(("Common_Save", "Save all "))));

    [Fact]
    public void ATextThatCannotMoveHasNoName() =>
        Assert.Equal(["-", "SaveAll"], Keys("<StackPanel><ComboBoxItem>Red apples</ComboBoxItem><Button Content=\"Save all\" /></StackPanel>", []));

    [Fact]
    public void ASuggestionAvoidsTheNamesOfTheGeneratedClass() =>
        Assert.Equal(["CultureText"], Keys("<Button Content=\"Culture\" />", []));

    // ------------------------------------------------------------------ Checks on a typed name
    [Fact]
    public void AnEmptyNameIsRefused() => Assert.Equal("Enter a name.", XamlLocaliseKeys.Validate("", "Save", [], [], out _));

    [Fact]
    public void ANameThatIsNotAnIdentifierIsRefused() =>
        Assert.Contains("C# identifier", XamlLocaliseKeys.Validate("1st", "Save", [], [], out _));

    [Fact]
    public void AKeywordIsRefused() => Assert.Equal("class is a C# keyword.", XamlLocaliseKeys.Validate("class", "Save", [], [], out _));

    [Fact]
    public void ANameTheTargetHoldsWithOtherTextIsRefused() =>
        Assert.Equal("Save is already a resource.", XamlLocaliseKeys.Validate("Save", "Save all", Entries(("Save", "Save")), [], out _));

    [Fact]
    public void ANameTheTargetHoldsWithTheSameTextIsUsed()
    {
        Assert.Null(XamlLocaliseKeys.Validate("Save", "Save all", Entries(("Save", "Save all")), [], out var existing));
        Assert.True(existing);
    }

    [Fact]
    public void ANameAnotherTextOfTheBatchUsesIsRefused()
    {
        var error = XamlLocaliseKeys.Validate("Save", "Save all", [], [("Save", "Save none")], out _);
        Assert.Equal("Save is also the name of \"Save none\" in this list. Give one of them another name.", error);
    }

    [Fact]
    public void ANameDifferingOnlyInCaseFromAnotherInTheBatchIsRefused() =>
        Assert.Contains("differing only in case", XamlLocaliseKeys.Validate("Save", "Save all", [], [("save", "Save all")], out _));

    [Fact]
    public void TheSameNameForTheSameTextIsAllowed() =>
        Assert.Null(XamlLocaliseKeys.Validate("Save", "Save all", [], [("Save", "Save all")], out _));

    [Fact]
    public void TextAResxCannotHoldIsRefused() =>
        Assert.Contains("U+0001", XamlLocaliseKeys.Validate("Save", "Save\u0001", [], [], out _));

    [Fact]
    public void ThePreviewShortensAndShowsLineBreaks() =>
        Assert.Equal("one⏎two " + new string('x', 32) + "…", XamlLocaliseKeys.Preview("one\ntwo " + new string('x', 40)));
}
