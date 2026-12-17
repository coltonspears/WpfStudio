using WpfStudio.Core.Git;
using WpfStudio.Core.Inputs;
using WpfStudio.Core.Tasks;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Tests;

public sealed class StructuredInputTests
{
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("feature/login")]
    [InlineData("fix-123")]
    [InlineData("release/1.2.3")]
    [InlineData("a.b")]
    [InlineData("user@host")]
    public void BranchNamesGitAcceptsHaveNoProblem(string? name) => Assert.Null(GitBranchNames.Problem(name, ["main", "feature/other"]));

    [Theory]
    [InlineData("my branch", "space")]
    [InlineData("a\tb", "control character")]
    [InlineData("a~b", "~")]
    [InlineData("a^b", "^")]
    [InlineData("a:b", ":")]
    [InlineData("a?b", "?")]
    [InlineData("a*b", "*")]
    [InlineData("a[b", "[")]
    [InlineData("a\\b", "\\")]
    [InlineData("-a", "hyphen")]
    [InlineData("@", "@")]
    [InlineData("HEAD", "HEAD")]
    [InlineData("a@{b", "@{")]
    [InlineData("a..b", "two dots")]
    [InlineData("/a", "slash")]
    [InlineData("a/", "slash")]
    [InlineData("a//b", "two slashes")]
    [InlineData("a.", "end with a dot")]
    [InlineData("feature/.hidden", ".hidden")]
    [InlineData(".a", "start with a dot")]
    [InlineData("topic.lock", ".lock")]
    [InlineData("topic.lock/b", ".lock")]
    public void BranchNamesGitRefusesSayWhy(string name, string expected)
    {
        string? problem = GitBranchNames.Problem(name);
        Assert.NotNull(problem);
        Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void BranchNamesSuggestAFixForSpaces() => Assert.Contains("my-new-branch", GitBranchNames.Problem("my new branch"), StringComparison.Ordinal);

    [Fact]
    public void BranchNamesCannotRepeatOrNestUnderExistingBranches()
    {
        Assert.Contains("already exists", GitBranchNames.Problem("main", ["main"]), StringComparison.Ordinal);
        Assert.Contains("under feature/", GitBranchNames.Problem("feature/x", ["feature"]), StringComparison.Ordinal);
        Assert.Contains("such as feature/x", GitBranchNames.Problem("feature", ["feature/x"]), StringComparison.Ordinal);
        // Differences in capital letters are Git's to judge, and a shared prefix without a slash is no conflict.
        Assert.Null(GitBranchNames.Problem("Main", ["main"]));
        Assert.Null(GitBranchNames.Problem("feature-x", ["feature", ""]));
    }

    [Fact]
    public void EditableChoicesPassTypedTextOnAndDropTheTextAComboBoxClearsWhileItsListIsReplaced()
    {
        string owner = "Left";
        var choices = new EditableChoices(() => owner, value => owner = value);
        var changes = new List<string?>();
        // A WPF ComboBox writes an empty text back when the list under its chosen item is replaced; imitate that.
        choices.PropertyChanged += (_, args) =>
        {
            changes.Add(args.PropertyName);
            if (args.PropertyName == nameof(EditableChoices.Items)) choices.Text = "";
        };

        choices.Replace(["Left", "Center", "Right"]);
        Assert.Equal("Left", owner);
        Assert.True(choices.HasItems);
        Assert.Equal([nameof(EditableChoices.Items), nameof(EditableChoices.HasItems), nameof(EditableChoices.Text)], changes);

        changes.Clear();
        choices.Replace(["Left", "Center", "Right"]);
        Assert.Empty(changes);

        choices.Text = "{Binding Alignment}";
        Assert.Equal("{Binding Alignment}", owner);
        choices.Text = null!;
        Assert.Equal("", owner);

        owner = "Right";
        changes.Clear();
        choices.NotifyTextChanged();
        Assert.Equal([nameof(EditableChoices.Text)], changes);
        Assert.Equal("Right", choices.Text);

        choices.Replace([]);
        Assert.False(choices.HasItems);
        Assert.Equal("Right", owner);
    }

    [Fact]
    public void TaskWorkingFoldersOfferTheVariablesThenEachProjectFolderInsideTheWorkspace()
    {
        string root = Path.Combine(Path.GetTempPath(), "repo");
        var choices = TaskWorkingDirectories.Choices(root,
        [
            Path.Combine(root, "src", "App"), Path.Combine(root, "src", "App"), Path.Combine(root, "tests", "App.Tests"),
            root, Path.Combine(Path.GetTempPath(), "elsewhere"), "", Path.Combine(root, "src", "Core")
        ]);
        Assert.Equal(["${workspaceFolder}", "${projectDir}", "${fileDirname}", "${workspaceFolder}/src/App", "${workspaceFolder}/src/Core", "${workspaceFolder}/tests/App.Tests"], choices);
        Assert.Equal(["${workspaceFolder}", "${projectDir}", "${fileDirname}"], TaskWorkingDirectories.Choices(null, [Path.Combine(root, "src")]));
    }

    [Fact]
    public void CompiledModeOffersTheProjectsViewsAndItsApplicationXaml()
    {
        string project = Path.Combine(Path.GetTempPath(), "Shop");
        string Rooted(string relative) => Path.Combine(project, relative);
        WpfItem[] items =
        [
            new("Window", "Shop.MainWindow", Rooted("MainWindow.xaml"), 1),
            new("UserControl", "Shop.Views.Cart", Rooted(Path.Combine("Views", "Cart.xaml")), 1),
            new("UserControl", "Loose.xaml", Rooted("Loose.xaml"), 1),
            new("Application", "Shop.App", Rooted("App.xaml"), 1),
            new("ResourceDictionary", "Theme.xaml", Rooted("Theme.xaml"), 1),
            new("SolidColorBrush", "Accent", Rooted("Theme.xaml"), 1, "Accent"),
            new("Style", "Button", Rooted("Theme.xaml"), 1),
            new("ViewModel", "Shop.MainViewModel", Rooted("MainViewModel.cs"), 1),
            new("Window", "Other.MainWindow", Path.Combine(Path.GetTempPath(), "Other", "MainWindow.xaml"), 1),
            new("Grid", "Shop.Nested", Rooted("MainWindow.xaml"), 12),
        ];
        var index = new WpfIndexSnapshot(items, [], [], [], new Dictionary<string, string>());
        string[] files = [.. items.Select(item => item.Path).Where(path => path.StartsWith(project, StringComparison.Ordinal)).Distinct()];

        Assert.Equal(["Shop.MainWindow", "Shop.Views.Cart"], CompiledPreviewChoices.ViewTypes(index, files));
        Assert.Equal(["App.xaml"], CompiledPreviewChoices.ApplicationResources(index, files, project));
        Assert.Empty(CompiledPreviewChoices.ViewTypes(index, []));
    }

    [Fact]
    public void PropertyValuesComeFromTheReportedNamesOrFromWpfsOwnTypes()
    {
        Assert.Equal(["True", "False"], PropertyValueChoices.For("System.Boolean"));
        Assert.Equal(["True", "False"], PropertyValueChoices.For("System.Nullable`1[[System.Boolean, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]"));
        Assert.Equal(["True", "False"], PropertyValueChoices.For("System.Nullable`1[[System.Boolean, mscorlib, Version=4.0.0.0]]"));
        Assert.Contains("Bold", PropertyValueChoices.For("System.Windows.FontWeight"));
        Assert.Contains("Transparent", PropertyValueChoices.For("System.Windows.Media.Brush"));
        Assert.Equal(["Visible", "Hidden", "Collapsed"], PropertyValueChoices.For("System.Windows.Visibility", ["Visible", "Hidden", "Collapsed"]));
        Assert.Equal(["Low", "High"], PropertyValueChoices.For("System.Boolean", ["Low", "High"]));
        Assert.Empty(PropertyValueChoices.For("System.Double"));
        Assert.Empty(PropertyValueChoices.For("System.Windows.Visibility", []));
        Assert.Empty(PropertyValueChoices.For(null));
        Assert.Empty(PropertyValueChoices.For("System.Nullable`1[[broken"));

        Assert.True(PropertyValueChoices.IsColor("System.Windows.Media.Color"));
        Assert.True(PropertyValueChoices.IsColor("System.Windows.Media.Brush"));
        Assert.False(PropertyValueChoices.IsColor("System.Windows.Media.SolidColorBrush"));
        Assert.False(PropertyValueChoices.IsColor(""));
        Assert.Equal(PropertyValueChoices.ColorNames.Count, PropertyValueChoices.ColorNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void SqlServersOfferSavedOnesFirstThenLocalServersThenLocalDbInstances()
    {
        Assert.Equal(["prod-sql,1433", "LOCALHOST", @".\SQLEXPRESS", @"(localdb)\MSSQLLocalDB", @"(localdb)\ProjectsV13"],
            SqlServerChoices.Servers(["prod-sql,1433", " ", null, "LOCALHOST", "prod-sql,1433"], ["MSSQLLocalDB", "ProjectsV13"]));
        Assert.Equal(["localhost", @".\SQLEXPRESS", SqlServerChoices.DefaultLocalDb], SqlServerChoices.Servers([], []));
    }

    [Fact]
    public void LocalDbInfoIsReadAsOneInstanceNamePerLineAndMessagesAreLeftOut()
    {
        Assert.Equal(["MSSQLLocalDB", "ProjectsV13", "Team_1"], SqlServerChoices.ParseLocalDbInfo("MSSQLLocalDB\r\nProjectsV13\r\n\r\n  Team_1  \r\nmssqllocaldb\r\n"));
        Assert.Empty(SqlServerChoices.ParseLocalDbInfo(null));
        Assert.Empty(SqlServerChoices.ParseLocalDbInfo("LocalDB is not supported on this platform."));
        Assert.Equal(SqlServerChoices.MaximumLocalDbInstances, SqlServerChoices.ParseLocalDbInfo(string.Join("\n", Enumerable.Range(0, 80).Select(i => "Instance" + i))).Count);
    }

    [Fact]
    public void ProviderTextIsEditedEntryByEntryAndKeepsWhatWasTyped()
    {
        const string typed = "MyCompany-Orders:0xF:5;System.Net.Http, Custom::3";
        Assert.Equal(["MyCompany-Orders:0xF:5", "System.Net.Http", "Custom::3"], EventProviderChoices.Entries(typed));
        Assert.Equal("System.Net.Http", EventProviderChoices.Find(typed, "system.net.http"));
        Assert.Null(EventProviderChoices.Find(typed, "System.Net"));
        Assert.Empty(EventProviderChoices.Entries("  "));

        var logging = EventProviderChoices.WellKnown.Single(choice => choice.Name == "Microsoft-Extensions-Logging");
        string added = EventProviderChoices.Set(typed, logging.Name, EventProviderChoices.Entry(logging, 3));
        Assert.Equal("MyCompany-Orders:0xF:5, System.Net.Http, Custom::3, Microsoft-Extensions-Logging:0x4:3", added);
        Assert.Equal("MyCompany-Orders:0xF:5, System.Net.Http::2", EventProviderChoices.Set("MyCompany-Orders:0xF:5 System.Net.Http", "System.Net.Http", EventProviderChoices.WithLevel("System.Net.Http", 2)));
        Assert.Equal("MyCompany-Orders:0xF:5, Custom::3", EventProviderChoices.Set(typed, "System.Net.Http", null));
        Assert.Equal("", EventProviderChoices.Set("", "System.Net.Http", null));
        // Every entry the checklist writes is read back the same way.
        foreach (var choice in EventProviderChoices.WellKnown)
            foreach (var level in EventProviderChoices.Levels)
            {
                string text = EventProviderChoices.Set(typed, choice.Name, EventProviderChoices.Entry(choice, level.Value));
                Assert.Equal(level.Value, EventProviderChoices.LevelOf(EventProviderChoices.Find(text, choice.Name)!));
                Assert.Equal(text, EventProviderChoices.Set(text, choice.Name, EventProviderChoices.Find(text, choice.Name)));
            }
    }

    [Theory]
    [InlineData("Name", null)]
    [InlineData("Name:0x1", null)]
    [InlineData("Name::", null)]
    [InlineData("Name:0x1:4", 4)]
    [InlineData("Name::verbose", 5)]
    [InlineData("Name::Warning", 3)]
    [InlineData("Name::9", null)]
    [InlineData("Name::loud", null)]
    [InlineData("Name:0x1:2:FilterSpecs=x", 2)]
    public void ProviderLevelsAreReadAsTheProfilerReadsThem(string entry, int? level) => Assert.Equal(level, EventProviderChoices.LevelOf(entry));

    [Fact]
    public void ChoosingALevelKeepsTypedKeywordsAndArguments()
    {
        Assert.Equal("Name:0xF:2:FilterSpecs=x", EventProviderChoices.WithLevel("Name:0xF:5:FilterSpecs=x", 2));
        Assert.Equal("Name::4", EventProviderChoices.WithLevel("Name", 4));
        Assert.Equal("Name:0x1:4", EventProviderChoices.WithLevel("Name:0x1", 4));
    }

    [Theory]
    [InlineData("CustomerView", null)]
    [InlineData("_Draft2", null)]
    [InlineData("", "Enter a name")]
    [InlineData(null, "Enter a name")]
    [InlineData("customer view", "Try CustomerView.")]
    [InlineData("  ", "cannot contain spaces.")]
    [InlineData("2Columns", "start with a digit")]
    [InlineData("Customer-View", "not -")]
    [InlineData("Café", "not é")]
    [InlineData("class", "C# keyword")]
    public void NewItemNamesSayWhatIsWrong(string? name, string? expected)
    {
        string? problem = ScaffoldingService.NameProblem(name);
        if (expected is null) Assert.Null(problem);
        else Assert.Contains(expected, problem, StringComparison.Ordinal);
    }
}
