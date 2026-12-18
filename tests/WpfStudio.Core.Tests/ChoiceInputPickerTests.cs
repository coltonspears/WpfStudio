using WpfStudio.Core.ChoiceInputs;

namespace WpfStudio.Core.Tests;

/// <summary>The third pass of pickers: the lists the converted boxes offer, and that a value already chosen stays among them.</summary>
public sealed class ChoiceInputPickerTests
{
    private static readonly string[] Installed = ["Cascadia Mono", "Consolas", "Arial", "Segoe UI"];

    // ------------------------------------------------------------------ Fonts

    [Fact]
    public void FontsListKeepsTheSavedFontWhenItIsNoLongerInstalled()
    {
        var list = ChoiceInputFonts.WithCurrent(Installed, "Fira Code");
        Assert.Equal(["Fira Code", .. Installed], list);
        // A list with fallbacks is kept whole, as it is saved.
        Assert.Equal("JetBrains Mono, Consolas", ChoiceInputFonts.WithCurrent(Installed, " JetBrains Mono, Consolas ")[0]);
    }

    [Theory]
    [InlineData("Consolas")]
    [InlineData("consolas")]
    [InlineData("")]
    [InlineData(null)]
    public void FontsListIsTheInstalledListItselfWhenItHasTheValue(string? current) =>
        Assert.Same(Installed, ChoiceInputFonts.WithCurrent(Installed, current));

    [Fact]
    public void AFontValueNamesItsFamiliesInOrder() =>
        Assert.Equal(["JetBrains Mono", "Consolas"], ChoiceInputFonts.Families(" JetBrains Mono ,Consolas,, "));

    [Theory]
    [InlineData("Fira Code", "Fira Code is not installed on this computer, so Consolas is used.")]
    [InlineData("Fira Code, Cascadia Mono, Consolas", "Fira Code is not installed on this computer, so Cascadia Mono, the next in the list, is used.")]
    public void AMissingFontSaysWhatIsDrawnInstead(string value, string expected) =>
        Assert.Equal(expected, ChoiceInputFonts.MissingNote(value, Installed, "Consolas"));

    [Theory]
    [InlineData("Consolas")]
    [InlineData("segoe ui, Arial")]
    [InlineData("Cascadia Mono, Fira Code")]
    [InlineData("Global Monospace")]
    [InlineData("./Fonts/#Inter")]
    [InlineData("pack://application:,,,/Shop;component/Fonts/#Inter")]
    [InlineData("{StaticResource BodyFont}")]
    [InlineData("")]
    public void AnInstalledCompositeOrFileFontHasNoNote(string value) => Assert.Null(ChoiceInputFonts.MissingNote(value, Installed, "Consolas"));

    [Fact]
    public void NothingIsSaidBeforeTheInstalledFontsAreKnown() => Assert.Null(ChoiceInputFonts.MissingNote("Fira Code", [], "Consolas"));

    // ------------------------------------------------------------------ Environment variable values

    [Theory]
    [InlineData("DOTNET_ENVIRONMENT", "Development,Staging,Production")]
    [InlineData("aspnetcore_environment", "Development,Staging,Production")]
    [InlineData(" DOTNET_gcServer ", "0,1")]
    [InlineData("DOTNET_TieredPGO", "0,1")]
    [InlineData("DOTNET_GCHeapHardLimit", "")]
    [InlineData("MY_SETTING", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void AWellKnownVariableOffersTheValuesItTakes(string? name, string expected) =>
        Assert.Equal(expected, string.Join(',', ChoiceInputEnvironment.ValuesFor(name)));

    [Fact]
    public void EverySwitchAndEnvironmentVariableOffersValuesTheProblemRuleAccepts() =>
        Assert.All(ChoiceInputEnvironment.WellKnown.Where(variable => variable.Values is not null), variable =>
            Assert.All(variable.Values!, value => Assert.Null(ChoiceInputEnvironment.Problem(variable.Name, value))));

    // ------------------------------------------------------------------ Git

    [Fact]
    public void BranchFoldersAreTheRepositorysMostUsedFirstThenCommonOnes()
    {
        var folders = ChoiceInputGit.BranchFolders(["main", "feature/a", "feature/b", "users/ana/spike", "fix/x", "fix/y", "fix/z", "  ", "/odd"]);
        Assert.Equal(["fix/", "feature/", "users/ana/", "bugfix/", "hotfix/", "release/"], folders);
    }

    [Fact]
    public void ARepositoryWithoutFoldersIsOfferedTheCommonOnes() =>
        Assert.Equal(ChoiceInputGit.CommonBranchFolders, ChoiceInputGit.BranchFolders(["main", "develop"]));

    [Fact]
    public void BranchFoldersAreBounded() => Assert.Equal(3, ChoiceInputGit.BranchFolders(Enumerable.Range(0, 40).Select(i => $"team{i}/work"), limit: 3).Count);

    [Fact]
    public void EveryOfferedFolderStartsANameGitTakes() =>
        Assert.All(ChoiceInputGit.BranchFolders(["feature/a", "users/ana/spike"]), folder => Assert.Null(WpfStudio.Core.Git.GitBranchNames.Problem(folder + "login")));

    [Fact]
    public void AuthorsAreListedOnceTheMostFrequentFirst()
    {
        var authors = ChoiceInputGit.Authors(["Ana", "Ben", "ana", "Ben", " Ben ", "", "Cy"]);
        Assert.Equal(["Ben", "Ana", "ana", "Cy"], authors);
        Assert.Single(ChoiceInputGit.Authors(["Ana", "Ben"], limit: 1));
    }
}
