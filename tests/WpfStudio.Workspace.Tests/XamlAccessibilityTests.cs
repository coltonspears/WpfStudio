using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Contracts;
using WpfStudio.Core.Accessibility;
using WpfStudio.Workspace.Xaml;
using WorkspaceDiagnostic = WpfStudio.Contracts.WorkspaceDiagnostic;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The accessibility rules: each one with markup it must report and, more often, markup it must leave alone; suppression
/// comments; settings; and the exact text of every fix. Raw literals have CRLF line endings in a Windows checkout, so every
/// text is normalized before offsets are compared.
/// </summary>
public sealed class XamlAccessibilityTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private const string SourcePath = "C:/Project/Views/View.xaml";
    private static readonly Lazy<CSharpCompilation> Fixture = new(CreateCompilation);
    private static string Assembly => Fixture.Value.Assembly.Identity.GetDisplayName();

    private static string Window(string body, string extra = "") => $"<Window {Ns}{extra}>{body}</Window>";

    private static IReadOnlyList<WorkspaceDiagnostic> Check(string text, XamlAccessibilitySettings? settings = null, bool semantic = false, XamlResourceContext? resources = null) =>
        XamlInspections.Analyze(SourcePath, text.ReplaceLineEndings("\n"), accessibility: new(settings ?? new(), semantic || resources is not null ? Fixture.Value : null, resources))
            .Where(issue => AccessibilityRules.IsAccessibilityDiagnostic(issue.Id)).ToArray();

    private static IEnumerable<string> Ids(string text, bool semantic = false, XamlResourceContext? resources = null) =>
        Check(text, semantic: semantic, resources: resources).Select(issue => issue.Id);

    // ------------------------------------------------------------------ WSA001: controls without a name

    [Theory]
    [InlineData("<Button><Image Source=\"save.png\"/></Button>", "Button")]
    [InlineData("<Button><Path Data=\"M0,0 L1,1\"/></Button>", "Button")]
    [InlineData("<ToggleButton><StackPanel><Ellipse/><Rectangle/></StackPanel></ToggleButton>", "ToggleButton")]
    [InlineData("<Button FontFamily=\"Segoe MDL2 Assets\" Content=\"&#xE74E;\"/>", "Button")]
    [InlineData("<Button><TextBlock FontFamily=\"Segoe Fluent Icons\" Text=\"&#xE711;\"/></Button>", "Button")]
    [InlineData("<CheckBox/>", "CheckBox")]
    [InlineData("<Button Content=\"\"/>", "Button")]
    [InlineData("<Menu><MenuItem><MenuItem.Header><Image Source=\"a.png\"/></MenuItem.Header></MenuItem></Menu>", "MenuItem")]
    [InlineData("<TabControl><TabItem/></TabControl>", "TabItem")]
    [InlineData("<Button AutomationProperties.Name=\"\"><Image/></Button>", "Button")]
    [InlineData("<Button ToolTip=\"Save\"><Image/></Button>", "Button")]
    public void ControlsAScreenReaderCannotNameAreReported(string body, string element)
    {
        var text = Window(body);
        var issue = Assert.Single(Check(text));
        Assert.Equal("WSA001", issue.Id);
        Assert.Equal("Info", issue.Severity);
        Assert.Equal(element, text.Substring(issue.Start, issue.Length));
        Assert.Contains("AutomationProperties.Name", issue.Message);
    }

    [Theory]
    [InlineData("<Button Content=\"Save\"/>")]
    [InlineData("<Button>Save</Button>")]
    [InlineData("<Button><![CDATA[Save & close]]></Button>")]
    [InlineData("<Button Content=\"{Binding Title}\"/>")]
    [InlineData("<Button Content=\"{StaticResource SaveText}\"/>")]
    [InlineData("<Button Content=\"{x:Static SystemParameters.CaptionHeight}\"/>")]
    [InlineData("<Button><StackPanel><Image/><TextBlock Text=\"Save\"/></StackPanel></Button>")]
    [InlineData("<Button><TextBlock Text=\"{Binding Name}\"/></Button>")]
    [InlineData("<Button><AccessText Text=\"_Save\"/></Button>")]
    [InlineData("<Button><Button.Content><TextBlock>Save</TextBlock></Button.Content></Button>")]
    [InlineData("<Button AutomationProperties.Name=\"Save\"><Image/></Button>")]
    [InlineData("<Button AutomationProperties.Name=\"{Binding Label}\"><Image/></Button>")]
    [InlineData("<Button AutomationProperties.LabeledBy=\"{Binding ElementName=Caption}\"><Image/></Button>")]
    [InlineData("<Button><AutomationProperties.Name>Save</AutomationProperties.Name><Image/></Button>")]
    [InlineData("<Button IsHitTestVisible=\"False\"><Image/></Button>")]
    [InlineData("<Button AutomationProperties.AccessibilityView=\"Raw\"><Image/></Button>")]
    [InlineData("<Button Style=\"{StaticResource IconButton}\"/>")]
    [InlineData("<Button ContentTemplate=\"{StaticResource Icon}\"/>")]
    [InlineData("<Menu><MenuItem Header=\"_File\"/><MenuItem Command=\"ApplicationCommands.Copy\"/><MenuItem Header=\"{Binding Title}\"/></Menu>")]
    [InlineData("<TabControl><TabItem Header=\"General\"><Image/></TabItem></TabControl>")]
    [InlineData("<Button><x:Custom/></Button>")]
    [InlineData("<Button xmlns:c=\"clr-namespace:Shop\"><c:Glyph Kind=\"Save\"/></Button>")]
    [InlineData("<TextBlock><Hyperlink NavigateUri=\"https://example.com\">Help</Hyperlink></TextBlock>")]
    [InlineData("<TextBlock><Hyperlink><Run Text=\"Help\"/></Hyperlink></TextBlock>")]
    // Commented-out markup and design-time elements are not on screen.
    [InlineData("<!-- <Button><Image/></Button> --><Grid/>")]
    [InlineData("<Grid xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" mc:Ignorable=\"d\"><d:Button><Image/></d:Button></Grid>")]
    public void ControlsWithANameOrThatMayHaveOneAreLeftAlone(string body) => Assert.DoesNotContain("WSA001", Ids(Window(body)));

    [Fact]
    public void AControlTemplateLeavesNamingToTheTemplatedControl()
    {
        var text = Window("""
            <Window.Resources>
              <ControlTemplate x:Key="Round" TargetType="Button">
                <Border><ContentPresenter/></Border>
              </ControlTemplate>
              <ControlTemplate x:Key="Clear" TargetType="ToggleButton">
                <Button/>
              </ControlTemplate>
            </Window.Resources>
            """);
        Assert.Empty(Check(text));
    }

    [Fact]
    public void ACustomControlIsJudgedAsTheControlItDerivesFromWhenTheProjectIsKnown()
    {
        var text = Window("<StackPanel><c:IconButton><Image/></c:IconButton><c:IconButton/><c:Gauge><Image/></c:Gauge></StackPanel>", " xmlns:c=\"clr-namespace:Shop.Controls\"");
        var issue = Assert.Single(Check(text, semantic: true), issue => issue.Id == "WSA001");
        Assert.Equal("c:IconButton", text.Substring(issue.Start, issue.Length));
        // Without the project nothing is known about c:IconButton.
        Assert.DoesNotContain("WSA001", Ids(text));
    }

    // ------------------------------------------------------------------ WSA002: inputs without a label

    [Theory]
    [InlineData("<TextBox/>")]
    [InlineData("<StackPanel><TextBlock Text=\"Name\"/><PasswordBox/></StackPanel>")]
    [InlineData("<ComboBox ItemsSource=\"{Binding Items}\"/>")]
    [InlineData("<Slider Minimum=\"0\" Maximum=\"10\"/>")]
    [InlineData("<StackPanel><Label Content=\"_Name\" Target=\"{Binding ElementName=Other}\"/><TextBox x:Name=\"Name\"/><TextBox x:Name=\"Other\"/></StackPanel>")]
    public void InputsNoLabelNamesAreReported(string body) => Assert.Single(Check(Window(body)), issue => issue.Id == "WSA002");

    [Theory]
    [InlineData("<TextBox AutomationProperties.Name=\"Search\"/>")]
    [InlineData("<TextBox AutomationProperties.LabeledBy=\"{Binding ElementName=Caption}\"/>")]
    [InlineData("<StackPanel><Label Content=\"_Name\" Target=\"{Binding ElementName=NameBox}\"/><TextBox x:Name=\"NameBox\"/></StackPanel>")]
    [InlineData("<StackPanel><Label Content=\"_Name\" Target=\"NameBox\"/><TextBox Name=\"NameBox\"/></StackPanel>")]
    [InlineData("<StackPanel><Label Content=\"_Name\" Target=\"{x:Reference NameBox}\"/><TextBox x:Name=\"NameBox\"/></StackPanel>")]
    // A Target that cannot be read could point at any named input.
    [InlineData("<StackPanel><Label Content=\"_Name\" Target=\"{Binding Path=Field, ElementName=Form}\"/><TextBox x:Name=\"NameBox\"/></StackPanel>")]
    [InlineData("<ProgressBar IsHitTestVisible=\"False\" AutomationProperties.AccessibilityView=\"Raw\"/>")]
    [InlineData("<ListView><ListView.View><GridView><GridViewColumn Header=\"Name\"><GridViewColumn.CellTemplate><DataTemplate><TextBox Text=\"{Binding Name}\"/></DataTemplate></GridViewColumn.CellTemplate></GridViewColumn></GridView></ListView.View></ListView>")]
    [InlineData("<DataGrid><DataGrid.Columns><DataGridTemplateColumn Header=\"Name\"><DataGridTemplateColumn.CellEditingTemplate><DataTemplate><TextBox/></DataTemplate></DataGridTemplateColumn.CellEditingTemplate></DataGridTemplateColumn></DataGrid.Columns></DataGrid>")]
    [InlineData("<Window.Resources><ControlTemplate x:Key=\"Box\" TargetType=\"ComboBox\"><TextBox x:Name=\"PART_EditableTextBox\"/></ControlTemplate></Window.Resources>")]
    public void LabelledInputsAreLeftAlone(string body) => Assert.DoesNotContain("WSA002", Ids(Window(body)));

    // ------------------------------------------------------------------ WSA003 and WSA004

    [Fact]
    public void AnAccessKeyWithoutTargetIsReportedButAnEscapedUnderscoreIsNot()
    {
        var issues = Check(Window("<StackPanel><Label Content=\"_Name\"/><Label Content=\"file__name\"/><Label>_Address</Label><Label><AccessText>_City</AccessText></Label><Label Content=\"_Zip\" Target=\"{Binding ElementName=Zip}\"/><TextBox x:Name=\"Zip\"/></StackPanel>"));
        Assert.Equal(["Alt+N", "Alt+A", "Alt+C"], issues.Where(issue => issue.Id == "WSA003").Select(issue => issue.Message[..5]));
    }

    [Theory]
    [InlineData("<Image Source=\"logo.png\"/>", true)]
    [InlineData("<Image Source=\"logo.png\" AutomationProperties.Name=\"Company logo\"/>", false)]
    [InlineData("<Image Source=\"logo.png\" AutomationProperties.AccessibilityView=\"Raw\"/>", false)]
    [InlineData("<Image Source=\"logo.png\" IsHitTestVisible=\"False\"/>", false)]
    [InlineData("<Button Content=\"Save\"><Button.ToolTip><Image/></Button.ToolTip></Button>", false)]
    [InlineData("<ListBox AutomationProperties.Name=\"People\"><ListBox.ItemTemplate><DataTemplate><Image Source=\"{Binding Photo}\"/></DataTemplate></ListBox.ItemTemplate></ListBox>", false)]
    [InlineData("<Window.Resources><Image x:Key=\"Logo\" Source=\"logo.png\"/></Window.Resources>", false)]
    public void ImagesOutsideNamedControlsAreSuggestedANameOnly(string body, bool reported)
    {
        var issues = Check(Window(body)).Where(issue => issue.Id == "WSA004").ToArray();
        Assert.Equal(reported, issues.Length == 1);
        Assert.All(issues, issue => Assert.Equal("Info", issue.Severity));
    }

    // ------------------------------------------------------------------ WSA005: duplicate access keys

    [Fact]
    public void DuplicateAccessKeysAreCountedPerMenuAndPerWindowButNotAcrossScopes()
    {
        var text = Window("""
            <DockPanel>
              <Menu>
                <MenuItem Header="_File">
                  <MenuItem Header="_Save"/>
                  <MenuItem Header="Save _As"/>
                  <MenuItem Header="_Print"/>
                  <MenuItem Header="_Properties"/>
                </MenuItem>
                <MenuItem Header="_Edit"/>
              </Menu>
              <StackPanel>
                <Button Content="_Save"/>
                <CheckBox Content="_Bold"/>
                <Button Content="_save as"/>
                <Button Content="__Underscored"/>
                <Button Content="{Binding Title}"/>
                <TabControl>
                  <TabItem Header="_General"><Button Content="_Bold again"/></TabItem>
                  <TabItem Header="_Graphics"/>
                </TabControl>
              </StackPanel>
            </DockPanel>
            """).ReplaceLineEndings("\n");
        var issues = Check(text).Where(issue => issue.Id == "WSA005").ToArray();
        Assert.Equal(["Header=\"_Properties\"", "Content=\"_save as\"", "Header=\"_Graphics\""], issues.Select(issue => text.Substring(issue.Start, issue.Length)));
        Assert.All(issues, issue => Assert.Equal("Warning", issue.Severity));
        Assert.Contains("Alt+P is also the access key of \"Print\" on line 6", issues[0].Message);
    }

    // ------------------------------------------------------------------ WSA006: mouse only

    [Theory]
    [InlineData("<Border MouseLeftButtonDown=\"OpenProfile\"><Image/></Border>", "MouseLeftButtonDown=\"OpenProfile\"")]
    [InlineData("<TextBlock Text=\"More\" PreviewMouseUp=\"ShowMore\"/>", "PreviewMouseUp=\"ShowMore\"")]
    [InlineData("<Grid><Grid.InputBindings><MouseBinding MouseAction=\"LeftClick\" Command=\"{Binding Open}\"/></Grid.InputBindings></Grid>", "MouseBinding")]
    public void ElementsOnlyAMouseCanUseAreWarnings(string body, string at)
    {
        var text = Window(body);
        var issue = Assert.Single(Check(text), issue => issue.Id == "WSA006");
        Assert.Equal("Warning", issue.Severity);
        Assert.StartsWith(at, text[issue.Start..]);
    }

    [Theory]
    [InlineData("<Border MouseLeftButtonDown=\"Open\" Focusable=\"True\" KeyDown=\"OpenKey\"/>")]
    [InlineData("<Border MouseLeftButtonDown=\"Open\" Focusable=\"True\"/>")]
    [InlineData("<Border MouseLeftButtonDown=\"Open\" KeyDown=\"OpenKey\"/>")]
    [InlineData("<Border MouseLeftButtonDown=\"TitleBar_Drag\"/>")]
    [InlineData("<Border MouseDown=\"OnResizeGrip\"/>")]
    [InlineData("<Grid><Grid.InputBindings><MouseBinding MouseAction=\"LeftClick\" Command=\"{Binding Open}\"/><KeyBinding Key=\"Enter\" Command=\"{Binding Open}\"/></Grid.InputBindings></Grid>")]
    [InlineData("<Button MouseLeftButtonDown=\"Open\" Content=\"Open\"/>")]
    [InlineData("<Window.Resources><ControlTemplate x:Key=\"T\" TargetType=\"Button\"><Border MouseLeftButtonDown=\"Open\"/></ControlTemplate></Window.Resources>")]
    [InlineData("<Border IsHitTestVisible=\"False\" MouseLeftButtonDown=\"Open\"/>")]
    [InlineData("<TreeView><TreeView.ItemTemplate><HierarchicalDataTemplate><DockPanel><DockPanel.InputBindings><MouseBinding Gesture=\"LeftDoubleClick\" Command=\"{Binding Open}\"/></DockPanel.InputBindings></DockPanel></HierarchicalDataTemplate></TreeView.ItemTemplate></TreeView>")]
    public void ElementsTheKeyboardCanReachOrThatArePointerGesturesAreLeftAlone(string body) => Assert.DoesNotContain("WSA006", Ids(Window(body)));

    // ------------------------------------------------------------------ WSA007 and WSA008: focus

    [Theory]
    [InlineData("<Button Content=\"Go\" Focusable=\"False\"/>", "Focusable=\"False\"")]
    [InlineData("<TextBox AutomationProperties.Name=\"Find\" IsTabStop=\"False\"/>", "IsTabStop=\"False\"")]
    [InlineData("<Window.Resources><Style x:Key=\"Token\" TargetType=\"Button\"><Setter Property=\"Focusable\" Value=\"False\"/></Style></Window.Resources>", "Setter")]
    public void ControlsTheKeyboardCannotReachAreSuggestions(string body, string at)
    {
        var text = Window(body);
        var issue = Assert.Single(Check(text), issue => issue.Id == "WSA007");
        Assert.Equal("Info", issue.Severity);
        Assert.StartsWith(at, text[issue.Start..]);
    }

    [Theory]
    [InlineData("<Button Content=\"Go\" Focusable=\"False\" IsEnabled=\"False\"/>")]
    [InlineData("<Button Content=\"Go\" Focusable=\"{Binding CanFocus}\"/>")]
    [InlineData("<ToolBar><Button Content=\"Go\" IsTabStop=\"False\"/></ToolBar>")]
    [InlineData("<ItemsControl><ItemsControl.ItemTemplate><DataTemplate><Button Content=\"Go\" Focusable=\"False\"/></DataTemplate></ItemsControl.ItemTemplate></ItemsControl>")]
    [InlineData("<Border Focusable=\"False\"/>")]
    public void FocusChangesThatDoNotStrandAControlAreLeftAlone(string body) => Assert.DoesNotContain("WSA007", Ids(Window(body)));

    [Fact]
    public void ARemovedFocusVisualIsReportedOnlyWhereNothingElseShowsFocus()
    {
        var text = Window("""
            <StackPanel>
              <StackPanel.Resources>
                <Style x:Key="Bare" TargetType="Button"><Setter Property="FocusVisualStyle" Value="{x:Null}"/></Style>
                <Style x:Key="Lit" TargetType="Button">
                  <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
                  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Border x:Name="Edge"/>
                    <ControlTemplate.Triggers><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Edge" Property="BorderBrush" Value="Blue"/></Trigger></ControlTemplate.Triggers>
                  </ControlTemplate></Setter.Value></Setter>
                </Style>
                <Style x:Key="Unlit" TargetType="{x:Type Button}">
                  <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
                  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Border/></ControlTemplate></Setter.Value></Setter>
                </Style>
                <Style x:Key="Borrowed" TargetType="Button"><Setter Property="FocusVisualStyle" Value="{x:Null}"/><Setter Property="Template" Value="{StaticResource Shared}"/></Style>
                <Style x:Key="Derived" TargetType="Button" BasedOn="{StaticResource Bare}"><Setter Property="FocusVisualStyle" Value="{x:Null}"/></Style>
                <Style x:Key="Field" TargetType="TextBox"><Setter Property="FocusVisualStyle" Value="{x:Null}"/></Style>
              </StackPanel.Resources>
              <Button Content="A" FocusVisualStyle="{x:Null}"/>
              <Button Content="B" FocusVisualStyle="{x:Null}" Style="{StaticResource Lit}"/>
              <TextBox AutomationProperties.Name="C" FocusVisualStyle="{x:Null}"/>
            </StackPanel>
            """).ReplaceLineEndings("\n");
        var issues = Check(text).Where(issue => issue.Id == "WSA008").ToArray();
        Assert.Equal(3, issues.Length);
        Assert.Equal([3, 11, 18], issues.Select(issue => issue.Line));
    }

    // ------------------------------------------------------------------ WSA009: contrast

    [Theory]
    [InlineData("<Border Background=\"White\"><TextBlock Text=\"Faint\" Foreground=\"#777\"/></Border>", "4.47:1", "Info")]
    [InlineData("<Border Background=\"#FFFFFF\"><TextBlock Text=\"Faint\" Foreground=\"#AAAAAA\"/></Border>", "2.32:1", "Warning")]
    [InlineData("<Grid Background=\"Black\"><StackPanel Background=\"Transparent\"><Label Content=\"Dim\" Foreground=\"#333333\"/></StackPanel></Grid>", "1.66:1", "Warning")]
    [InlineData("<Border><Border.Background><SolidColorBrush Color=\"White\"/></Border.Background><TextBlock Text=\"x\"><TextBlock.Foreground><SolidColorBrush Color=\"#999\"/></TextBlock.Foreground></TextBlock></Border>", "2.84:1", "Warning")]
    [InlineData("<Button Content=\"Go\" Foreground=\"#888\" Background=\"#FFF\"/>", "3.54:1", "Info")]
    public void TextBelowTheWcagMinimumIsReportedWithItsRatioAndColours(string body, string ratio, string severity)
    {
        var issue = Assert.Single(Check(Window(body)), issue => issue.Id == "WSA009");
        Assert.Contains(ratio, issue.Message);
        Assert.Equal(severity, issue.Severity);
    }

    [Theory]
    // #767676 on white is 4.54:1, just enough.
    [InlineData("<Border Background=\"White\"><TextBlock Text=\"Fine\" Foreground=\"#767676\"/></Border>")]
    // Large text needs 3:1: 24 and up, or 18.66 and bold.
    [InlineData("<Border Background=\"White\"><TextBlock Text=\"Big\" FontSize=\"24\" Foreground=\"#888\"/></Border>")]
    [InlineData("<Border Background=\"White\"><TextBlock Text=\"Big\" FontSize=\"19\" FontWeight=\"Bold\" Foreground=\"#888\"/></Border>")]
    [InlineData("<StackPanel TextElement.FontSize=\"30\" Background=\"White\"><TextBlock Text=\"Big\" Foreground=\"#888\"/></StackPanel>")]
    // Unknown on either side, see-through or not text: silent.
    [InlineData("<Border Background=\"White\"><TextBlock Text=\"x\" Foreground=\"{Binding Color}\"/></Border>")]
    [InlineData("<Border Background=\"{x:Static SystemColors.WindowBrush}\"><TextBlock Text=\"x\" Foreground=\"#777\"/></Border>")]
    [InlineData("<Border><TextBlock Text=\"x\" Foreground=\"#777\"/></Border>")]
    [InlineData("<Border Background=\"White\" Opacity=\"0.5\"><TextBlock Text=\"x\" Foreground=\"#777\"/></Border>")]
    [InlineData("<Border Background=\"#80FFFFFF\"><TextBlock Text=\"x\" Foreground=\"#777\"/></Border>")]
    [InlineData("<Border Background=\"White\"><TextBlock Text=\"x\" Foreground=\"#80000000\"/></Border>")]
    [InlineData("<Border><Border.Background><LinearGradientBrush><GradientStop Color=\"White\"/></LinearGradientBrush></Border.Background><TextBlock Text=\"x\" Foreground=\"#777\"/></Border>")]
    [InlineData("<Border Background=\"White\"><TextBlock Foreground=\"#777\"/></Border>")]
    [InlineData("<Border Background=\"White\"><Button Content=\"x\"><TextBlock Text=\"y\" Foreground=\"#777\"/></Button></Border>")]
    [InlineData("<Border Background=\"White\"><TextBlock Text=\"x\" Foreground=\"{StaticResource Faint}\"/></Border>")]
    public void ContrastIsOnlyJudgedWhereBothColoursAreKnownAndOpaque(string body) => Assert.DoesNotContain("WSA009", Ids(Window(body)));

    [Fact]
    public void ResourceBrushesAreResolvedThroughTheIndexAndEveryThemeThatDeclaresThem()
    {
        const string theme = "<ResourceDictionary " + Ns + "><Color x:Key=\"MutedColor\">{0}</Color><SolidColorBrush x:Key=\"MutedBrush\" Color=\"{{StaticResource MutedColor}}\"/><SolidColorBrush x:Key=\"PageBrush\" Color=\"{1}\"/></ResourceDictionary>";
        var dark = Doc("Themes/Dark.xaml", string.Format(theme, "#8A8A8A", "#1E1E1E"));
        var light = Doc("Themes/Light.xaml", string.Format(theme, "#A0A0A0", "#FFFFFF"));
        var app = Doc("App.xaml", $"<Application {Ns}><Application.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Themes/Dark.xaml\"/></ResourceDictionary.MergedDictionaries></ResourceDictionary></Application.Resources></Application>", "ApplicationDefinition");
        var text = Window("<Grid Background=\"{DynamicResource PageBrush}\"><TextBlock Text=\"Hint\" Foreground=\"{DynamicResource MutedBrush}\"/></Grid>");
        var context = new XamlResourceContext(SourcePath, Assembly, [new(SourcePath, text, Assembly, "Views/View.xaml", "Page"), app, dark, light], app.Path);
        // Dark is 5.04:1 and fine; Light, swapped in at run time, is 2.61:1.
        var issue = Assert.Single(Check(text, resources: context), issue => issue.Id == "WSA009");
        Assert.Contains("2.61:1 (#A0A0A0 on #FFFFFF) in Light.xaml", issue.Message);
        Assert.Equal("Warning", issue.Severity);

        // A StaticResource is what the merged dictionaries say, and local resources resolve without the project's.
        var local = Window("<Grid><Grid.Resources><SolidColorBrush x:Key=\"Faint\" Color=\"#999\"/></Grid.Resources><Border Background=\"White\"><TextBlock Text=\"x\" Foreground=\"{StaticResource Faint}\"/></Border></Grid>");
        Assert.Contains("2.84:1", Assert.Single(Check(local, semantic: true), issue => issue.Id == "WSA009").Message);
        var faded = local.Replace("Color=\"#999\"", "Color=\"#999\" Opacity=\"0.8\"", StringComparison.Ordinal);
        Assert.DoesNotContain("WSA009", Ids(faded, semantic: true));
    }

    // ------------------------------------------------------------------ WSA010

    [Theory]
    [InlineData("<ListView><ListView.View><GridView><GridViewColumn DisplayMemberBinding=\"{Binding Name}\"/></GridView></ListView.View></ListView>", true)]
    [InlineData("<DataGrid><DataGrid.Columns><DataGridTextColumn Binding=\"{Binding Name}\" Header=\"\"/></DataGrid.Columns></DataGrid>", true)]
    [InlineData("<DataGrid><DataGrid.Columns><DataGridTextColumn Binding=\"{Binding Name}\" Header=\"Name\"/></DataGrid.Columns></DataGrid>", false)]
    [InlineData("<DataGrid><DataGrid.Columns><DataGridCheckBoxColumn Header=\"{Binding Caption}\"/></DataGrid.Columns></DataGrid>", false)]
    [InlineData("<DataGrid><DataGrid.Columns><DataGridTemplateColumn HeaderTemplate=\"{StaticResource Head}\"/></DataGrid.Columns></DataGrid>", false)]
    [InlineData("<ListView><ListView.View><GridView><GridViewColumn><GridViewColumn.Header><TextBlock Text=\"Name\"/></GridViewColumn.Header></GridViewColumn></GridView></ListView.View></ListView>", false)]
    public void ColumnsWithoutHeadersAreReported(string body, bool reported) =>
        Assert.Equal(reported, Ids(Window(body)).Contains("WSA010"));

    // ------------------------------------------------------------------ Suppression and settings

    [Fact]
    public void CommentsSilenceOneRuleForOneElementOrEveryRuleForTheFile()
    {
        var text = Window("""
            <StackPanel>
              <!-- a11y: ignore WSA001 -->
              <Button><Image/></Button>
              <!-- a11y: ignore WSA002 -->
              <Button><Image/></Button>
              <!-- a11y: ignore -->
              <TextBox/>
              <TextBox/>
            </StackPanel>
            """);
        Assert.Equal([("WSA001", 5), ("WSA002", 8)], Check(text).Select(issue => (issue.Id, issue.Line)));
        Assert.Empty(Check("<!-- a11y: ignore -->\n" + text));
        Assert.Equal(["WSA002"], Ids("<!-- a11y: ignore WSA001 -->" + text).Distinct());
        // Only the a11y form is a suppression.
        Assert.Equal(3, Check(text.Replace("a11y: ignore WSA001", "ignore WSA001", StringComparison.Ordinal)).Count);
    }

    [Fact]
    public void SettingsSwitchTheCheckerOffOrChangeEachRule()
    {
        var text = Window("<StackPanel><Button><Image/></Button><TextBox/><Border MouseLeftButtonDown=\"Open\"/></StackPanel>");
        Assert.Equal([("WSA001", "Info"), ("WSA002", "Info"), ("WSA006", "Warning")], Check(text).Select(issue => (issue.Id, issue.Severity)));
        Assert.Empty(Check(text, new() { Enabled = false }));
        var settings = new XamlAccessibilitySettings { Levels = { ["WSA001"] = AccessibilityLevel.Warning, ["WSA002"] = AccessibilityLevel.Off, ["WSA006"] = AccessibilityLevel.Suggestion } };
        Assert.Equal([("WSA001", "Warning"), ("WSA006", "Info")], Check(text, settings).Select(issue => (issue.Id, issue.Severity)));
        // Without a context nothing is checked, as for every caller that does not ask.
        Assert.DoesNotContain(XamlInspections.Analyze(SourcePath, text), issue => issue.Id.StartsWith("WSA", StringComparison.Ordinal));
    }

    [Fact]
    public void UnfinishedMarkupIsNotChecked() =>
        Assert.Empty(Check($"<Window {Ns}><Button><Image/></Button><TextBox"));

    // ------------------------------------------------------------------ Fixes

    [Fact]
    public void AddingANamePrefillsItFromTheTooltipTheNameTheCommandOrTheHandler()
    {
        Assert.Equal(Window("<Button AutomationProperties.Name=\"Save all\" ToolTip=\"Save all\"><Image/></Button>"),
            Apply(Window("<$$Button ToolTip=\"Save all\"><Image/></Button>"), "Add AutomationProperties.Name=\"Save all\""));
        Assert.Equal(Window("<Button AutomationProperties.Name=\"Save as\" x:Name=\"saveAsButton\"><Image/></Button>"),
            Apply(Window("<Button$$ x:Name=\"saveAsButton\"><Image/></Button>"), "Add AutomationProperties.Name=\"Save as\""));
        Assert.Equal(Window("<Button AutomationProperties.Name=\"Open file\" Command=\"{Binding OpenFileCommand}\"><Image/></Button>"),
            Apply(Window("<Button Command=\"{Binding OpenFileCommand}\"$$><Image/></Button>"), "Add AutomationProperties.Name=\"Open file\""));
        Assert.Equal(Window("<Button AutomationProperties.Name=\"Delete\" Click=\"OnDeleteClick\"><Image/></Button>"),
            Apply(Window("<Button Click=\"OnDeleteClick\"$$><Image/></Button>"), "Add AutomationProperties.Name=\"Delete\""));
        Assert.Equal(Window("<Button AutomationProperties.Name=\"\"><Image/></Button>"), Apply(Window("<$$Button><Image/></Button>"), "Add AutomationProperties.Name"));
        // A prefixed presentation namespace is used as declared.
        const string prefixed = "<p:Window xmlns:p=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><p:Button$$><p:Image/></p:Button></p:Window>";
        Assert.Equal(prefixed.Replace("$$", "", StringComparison.Ordinal).Replace("<p:Button>", "<p:Button p:AutomationProperties.Name=\"\">", StringComparison.Ordinal),
            Apply(prefixed, "Add AutomationProperties.Name"));
    }

    [Fact]
    public void AnInputIsLabelledByTheTextOrLabelBeforeItNamingWhatNeedsAName()
    {
        var marked = Window("<StackPanel><TextBlock Text=\"User name:\"/><$$TextBox/></StackPanel>");
        Assert.Equal(Window("<StackPanel><TextBlock x:Name=\"userNameLabel\" Text=\"User name:\"/><TextBox AutomationProperties.LabeledBy=\"{Binding ElementName=userNameLabel}\"/></StackPanel>"),
            Apply(marked, "Label it with \"User name\" (the text before it)"));
        var taken = Window("<StackPanel><Grid x:Name=\"userNameLabel\"/><TextBlock Text=\"User name:\"/><$$TextBox/></StackPanel>");
        Assert.Contains("x:Name=\"userNameLabel2\"", Apply(taken, "Label it with \"User name\" (the text before it)"));
        var label = Window("<StackPanel><Label Content=\"_Email\"/><TextBox x:Name=\"Mail\"$$/></StackPanel>");
        Assert.Equal(Window("<StackPanel><Label Target=\"{Binding ElementName=Mail}\" Content=\"_Email\"/><TextBox x:Name=\"Mail\"/></StackPanel>"),
            Apply(label, "Point the label \"Email\" at this text box"));
        var target = Window("<StackPanel><$$Label Content=\"_City\"/><ComboBox/></StackPanel>");
        Assert.Equal(Window("<StackPanel><Label Target=\"{Binding ElementName=cityComboBox}\" Content=\"_City\"/><ComboBox x:Name=\"cityComboBox\"/></StackPanel>"),
            Apply(target, "Set Target to the combo box after it"));
    }

    [Fact]
    public void ADuplicateAccessKeyMovesToTheFirstFreeLetter()
    {
        var marked = Window("<StackPanel><Button Content=\"_Save\"/><Button Content=\"_Stop$$\"/><Button Content=\"_Tidy\"/></StackPanel>");
        Assert.Equal(Window("<StackPanel><Button Content=\"_Save\"/><Button Content=\"St_op\"/><Button Content=\"_Tidy\"/></StackPanel>"),
            Apply(marked, "Use Alt+O instead"));
    }

    [Fact]
    public void AMouseOnlyElementGoesInAButtonThatDrawsNothingWhenItsHandlerFitsClick()
    {
        const string root = " x:Class=\"Shop.Views.Card\"";
        // The Button presents the element and nothing else, with the foreground the element inherited, so a card keeps its width and colours.
        var fits = Window("<Grid><$$Border Grid.Row=\"1\" Margin=\"4\" MouseLeftButtonUp=\"Open\" Padding=\"2\"><TextBlock Text=\"Profile\"/></Border></Grid>", root);
        Assert.Equal(Window("<Grid><Button Click=\"Open\" Style=\"{x:Null}\" Foreground=\"{Binding (TextElement.Foreground), RelativeSource={RelativeSource AncestorType=FrameworkElement}}\" Grid.Row=\"1\" Margin=\"4\"><Button.Template><ControlTemplate TargetType=\"Button\"><ContentPresenter/></ControlTemplate></Button.Template><Border Padding=\"2\"><TextBlock Text=\"Profile\"/></Border></Button></Grid>", root),
            Apply(fits, "Put it in a Button that calls Open on click and from the keyboard", semantic: true));
        // MouseButtonEventArgs is not what Click passes; the handler would not compile.
        var mouse = Window("<Grid><$$Border MouseLeftButtonUp=\"Pressed\"/></Grid>", root);
        Assert.DoesNotContain(Titles(mouse, semantic: true), title => title.StartsWith("Put it in a Button", StringComparison.Ordinal));
        var binding = Window("<Grid><$$Image Source=\"a.png\"><Image.InputBindings><MouseBinding MouseAction=\"LeftClick\" Command=\"{Binding Open}\" CommandParameter=\"x\"/></Image.InputBindings></Image></Grid>");
        Assert.Equal(Window("<Grid><Button Command=\"{Binding Open}\" CommandParameter=\"x\" Style=\"{x:Null}\" Foreground=\"{Binding (TextElement.Foreground), RelativeSource={RelativeSource AncestorType=FrameworkElement}}\"><Button.Template><ControlTemplate TargetType=\"Button\"><ContentPresenter/></ControlTemplate></Button.Template><Image Source=\"a.png\"></Image></Button></Grid>"),
            Apply(binding, "Put it in a Button that runs the same command on click and from the keyboard"));
        // The app's flat button style, when one is in scope.
        var styled = Window("<Grid><Grid.Resources><Style x:Key=\"QuietButton\" TargetType=\"Button\"/></Grid.Resources><$$TextBlock Text=\"More\" MouseLeftButtonUp=\"Open\"/></Grid>", root);
        Assert.Contains("<Button Click=\"Open\" Style=\"{StaticResource QuietButton}\"><TextBlock Text=\"More\"/></Button>", Apply(styled, "Put it in a Button that calls Open on click and from the keyboard", semantic: true));
        // The fixed markup is no longer reported.
        Assert.DoesNotContain("WSA006", Ids(Apply(fits, "Put it in a Button that calls Open on click and from the keyboard", semantic: true)));
    }

    [Theory]
    // The handler reads its sender, which would be the Button.
    [InlineData("<Image Source=\"a.png\" MouseLeftButtonUp=\"UsesSender\"/>")]
    [InlineData("<Image Source=\"a.png\" MouseLeftButtonUp=\"UsesRenamedSender\"/>")]
    // Not in the code-behind, or only in metadata: what it does cannot be read.
    [InlineData("<Image Source=\"a.png\" MouseLeftButtonUp=\"Missing\"/>")]
    // Another button, a press, any button, or a tunnelling event: Click is a left click on release.
    [InlineData("<Image Source=\"a.png\" MouseLeftButtonDown=\"Open\"/>")]
    [InlineData("<Image Source=\"a.png\" MouseUp=\"Open\"/>")]
    [InlineData("<Image Source=\"a.png\" MouseDown=\"Open\"/>")]
    [InlineData("<Image Source=\"a.png\" PreviewMouseLeftButtonUp=\"Open\"/>")]
    // Two mouse actions: one of them would be lost or wired to the wrong gesture.
    [InlineData("<Border PreviewMouseLeftButtonDown=\"DragStart\" MouseLeftButtonUp=\"Open\"/>")]
    [InlineData("<Border MouseRightButtonUp=\"Open\" MouseLeftButtonUp=\"Open\"/>")]
    [InlineData("<Border MouseLeftButtonUp=\"Open\"><Border.InputBindings><MouseBinding MouseAction=\"LeftClick\" Command=\"{Binding Open}\"/></Border.InputBindings></Border>")]
    // Its own DataContext, even a literal one.
    [InlineData("<Border DataContext=\"x\" MouseLeftButtonUp=\"Open\"/>")]
    public void TheButtonIsNotOfferedWhereItCouldDoSomethingElse(string body)
    {
        var marked = Window("<Grid>" + body.Insert(1, "$$") + "</Grid>", " x:Class=\"Shop.Views.Card\"");
        Assert.Contains("WSA006", Ids(marked.Replace("$$", "", StringComparison.Ordinal), semantic: true));
        Assert.DoesNotContain(Titles(marked, semantic: true), title => title.StartsWith("Put it in a Button", StringComparison.Ordinal));
    }

    [Fact]
    public void TheIgnoreCommentAddsNoTextWhereWhiteSpaceIsKept()
    {
        var marked = Window("<TextBlock xml:space=\"preserve\">Hello\n    <$$Image Source=\"a.png\"/></TextBlock>");
        var ignored = Apply(marked, "Ignore WSA004 here");
        Assert.Equal(Window("<TextBlock xml:space=\"preserve\">Hello\n    <!-- a11y: ignore WSA004 --><Image Source=\"a.png\"/></TextBlock>"), ignored);
        Assert.DoesNotContain("WSA004", Ids(ignored));
        // Below an element that sets it back to default, the comment goes on its own line as usual.
        var reset = Window("<StackPanel xml:space=\"preserve\"><TextBlock xml:space=\"default\">Hello\n    <$$Image Source=\"a.png\"/></TextBlock></StackPanel>");
        Assert.Contains("<!-- a11y: ignore WSA004 -->\n    <Image", Apply(reset, "Ignore WSA004 here"), StringComparison.Ordinal);
    }

    [Fact]
    public void FixesKeepTheFilesLineEndingsAndWorkOnAttributesOverSeveralLines()
    {
        var marked = Window("\r\n  <StackPanel>\r\n    <$$Button\r\n        ToolTip=\"Close\"\r\n        Focusable=\"False\">\r\n      <Image/>\r\n    </Button>\r\n  </StackPanel>\r\n");
        Assert.Equal(Window("\r\n  <StackPanel>\r\n    <!-- a11y: ignore WSA001 -->\r\n    <Button\r\n        ToolTip=\"Close\"\r\n        Focusable=\"False\">\r\n      <Image/>\r\n    </Button>\r\n  </StackPanel>\r\n"),
            Apply(marked, "Ignore WSA001 here", normalize: false));
        Assert.Equal(Window("\r\n  <StackPanel>\r\n    <Button\r\n        ToolTip=\"Close\">\r\n      <Image/>\r\n    </Button>\r\n  </StackPanel>\r\n"),
            Apply(marked, "Remove Focusable=\"False\"", normalize: false));
        Assert.Equal(Window("\r\n  <StackPanel>\r\n    <Button AutomationProperties.Name=\"Close\"\r\n        ToolTip=\"Close\"\r\n        Focusable=\"False\">\r\n      <Image/>\r\n    </Button>\r\n  </StackPanel>\r\n"),
            Apply(marked, "Add AutomationProperties.Name=\"Close\"", normalize: false));
        // The comment the fix writes silences the finding.
        var ignored = Apply(marked, "Ignore WSA001 here", normalize: false);
        Assert.DoesNotContain(Check(ignored), issue => issue.Id == "WSA001");
    }

    [Fact]
    public void NoFixIsOfferedWhereNothingIsReportedOrTheRuleIsOff()
    {
        Assert.Empty(Titles(Window("<$$Button Content=\"Save\"/>")));
        var settings = new XamlAccessibilitySettings { Levels = { ["WSA001"] = AccessibilityLevel.Off } };
        Assert.Empty(Titles(Window("<$$Button><Image/></Button>"), settings: settings));
        Assert.Empty(Titles(Window("<$$Button><Image/></Button>"), settings: new() { Enabled = false }));
    }

    [Fact]
    public void AnEmptyNameIsFilledInRatherThanWrittenTwice()
    {
        Assert.Equal(Window("<Button AutomationProperties.Name=\"Save\" ToolTip=\"Save\"><Image/></Button>"),
            Apply(Window("<$$Button AutomationProperties.Name=\"\" ToolTip=\"Save\"><Image/></Button>"), "Add AutomationProperties.Name=\"Save\""));
        Assert.Equal(Window("<Button ToolTip=\"Save\" AutomationProperties.Name=\"Save\"><Image/></Button>"),
            Apply(Window("<$$Button ToolTip=\"Save\" AutomationProperties.Name=\" \"><Image/></Button>"), "Add AutomationProperties.Name=\"Save\""));
        Assert.Equal(Window("<TextBox x:Name=\"searchBox\" AutomationProperties.Name=\"Search\"/>"),
            Apply(Window("<$$TextBox x:Name=\"searchBox\" AutomationProperties.Name=\"\"/>"), "Add AutomationProperties.Name=\"Search\""));
        const string prefixed = "<p:Window xmlns:p=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><p:Image$$ p:AutomationProperties.Name=\"\"/></p:Window>";
        // Nothing to suggest and a name already written: there is nothing to add.
        Assert.DoesNotContain("Add AutomationProperties.Name", Titles(prefixed));
        Assert.Contains("Ignore WSA004 here", Titles(prefixed));
    }

    [Fact]
    public void AMouseBindingStaysWhereItIsWhenMovingItCouldChangeWhatItDoes()
    {
        static bool Offered(string body) => Titles(Window(body)).Any(title => title.StartsWith("Put it in a Button", StringComparison.Ordinal));
        const string open = "<MouseBinding MouseAction=\"LeftClick\" Command=\"{Binding Open}\"/>";
        Assert.True(Offered($"<Grid><$$Border><Border.InputBindings>{open}</Border.InputBindings></Border></Grid>"));
        // The element's own DataContext is what the command binds to; on a Button outside it, the binding would read the outer one.
        Assert.False(Offered($"<Grid><$$Border DataContext=\"{{Binding SelectedItem}}\"><Border.InputBindings>{open}</Border.InputBindings></Border></Grid>"));
        Assert.False(Offered($"<Grid><$$Border><Border.DataContext><Binding Path=\"SelectedItem\"/></Border.DataContext><Border.InputBindings>{open}</Border.InputBindings></Border></Grid>"));
        // Its own resources: a resource reference would be looked up from the Button, outside them.
        Assert.False(Offered("<Grid><$$Border><Border.Resources><RoutedUICommand x:Key=\"Go\"/></Border.Resources><Border.InputBindings><MouseBinding MouseAction=\"LeftClick\" Command=\"{StaticResource Go}\"/></Border.InputBindings></Border></Grid>"));
        // A relative source starts from somewhere else once moved.
        Assert.False(Offered("<Grid><$$Border><Border.InputBindings><MouseBinding MouseAction=\"LeftClick\" Command=\"{Binding DataContext.Open, RelativeSource={RelativeSource AncestorType=Grid}}\"/></Border.InputBindings></Border></Grid>"));
        // A layout value moved to the Button is a binding too.
        Assert.False(Offered($"<Grid><$$Border DataContext=\"{{Binding Row}}\" Grid.Row=\"{{Binding Index}}\" MouseLeftButtonUp=\"Open\"/></Grid>"));
        // Click is one left click: a double click, another button, a modifier or a command target is a different action.
        Assert.False(Offered("<Grid><$$Border><Border.InputBindings><MouseBinding MouseAction=\"LeftDoubleClick\" Command=\"{Binding Open}\"/></Border.InputBindings></Border></Grid>"));
        Assert.False(Offered("<Grid><$$Border><Border.InputBindings><MouseBinding Gesture=\"Ctrl+LeftClick\" Command=\"{Binding Open}\"/></Border.InputBindings></Border></Grid>"));
        Assert.False(Offered("<Grid><$$Border><Border.InputBindings><MouseBinding Command=\"{Binding Open}\"/></Border.InputBindings></Border></Grid>"));
        Assert.False(Offered("<Grid><$$Border><Border.InputBindings><MouseBinding MouseAction=\"LeftClick\" Command=\"Open\" CommandTarget=\"{Binding ElementName=Editor}\"/></Border.InputBindings></Border></Grid>"));
        Assert.True(Offered("<Grid><$$Border><Border.InputBindings><MouseBinding Gesture=\"LeftClick\" Command=\"{Binding Open}\"/></Border.InputBindings></Border></Grid>"));
        // Any DataContext of its own withholds it, even a literal one with a static command.
        Assert.False(Offered("<Grid><$$Border DataContext=\"x\"><Border.InputBindings><MouseBinding MouseAction=\"LeftClick\" Command=\"{x:Static ApplicationCommands.Open}\"/></Border.InputBindings></Border></Grid>"));
    }

    [Fact]
    public void WhereTheElementSitsAndWhetherItShowsMoveToTheButton()
    {
        const string root = " x:Class=\"Shop.Views.Card\"";
        var marked = Window("<Grid><$$Border Panel.ZIndex=\"2\" DockPanel.Dock=\"Top\" Visibility=\"{Binding HasMore}\" IsEnabled=\"False\" HorizontalAlignment=\"Left\" Width=\"20\" MouseLeftButtonUp=\"Open\"/></Grid>", root);
        Assert.Equal(Window("<Grid><Button Click=\"Open\" Style=\"{x:Null}\" Foreground=\"{Binding (TextElement.Foreground), RelativeSource={RelativeSource AncestorType=FrameworkElement}}\" Panel.ZIndex=\"2\" DockPanel.Dock=\"Top\" Visibility=\"{Binding HasMore}\" IsEnabled=\"False\" HorizontalAlignment=\"Left\"><Button.Template><ControlTemplate TargetType=\"Button\"><ContentPresenter/></ControlTemplate></Button.Template><Border Width=\"20\"/></Button></Grid>", root),
            Apply(marked, "Put it in a Button that calls Open on click and from the keyboard", semantic: true));
        // An attached layout property written as an element cannot follow as an attribute: no fix.
        var element = Window("<Grid><$$Border MouseLeftButtonUp=\"Open\"><Grid.Row>1</Grid.Row></Border></Grid>", root);
        Assert.DoesNotContain(Titles(element, semantic: true), title => title.StartsWith("Put it in a Button", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<Window {0} AutomationProperties.Name=\"Editor\"><Button><Image/></Button></Window>", "WSA001")]
    [InlineData("<Window {0}><Grid AutomationProperties.Name=\"Form\"><TextBox/></Grid></Window>", "WSA002")]
    [InlineData("<Window {0}><StackPanel AutomationProperties.Name=\"Toolbar\"><Button><Image/></Button></StackPanel></Window>", "WSA001")]
    [InlineData("<Window {0}><UserControl AutomationProperties.Name=\"Card\"><Image Source=\"a.png\"/></UserControl></Window>", "WSA004")]
    [InlineData("<Window {0}><TabControl><TabItem Header=\"General\" AutomationProperties.Name=\"General\"><Button><Image/></Button></TabItem></TabControl></Window>", "WSA001")]
    [InlineData("<Window {0}><Menu><MenuItem Header=\"_File\" AutomationProperties.Name=\"File\"><MenuItem><MenuItem.Icon><Image/></MenuItem.Icon></MenuItem></MenuItem></Menu></Window>", "WSA001")]
    [InlineData("<Window {0}><Expander AutomationProperties.Name=\"More\"><TextBox/></Expander></Window>", "WSA002")]
    public void ANameOnAContainerDoesNotHideWhatIsInsideIt(string format, string id) =>
        Assert.Contains(id, Ids(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, Ns)));

    [Theory]
    [InlineData("<Button AutomationProperties.Name=\"Save\"><StackPanel><Image Source=\"a.png\"/></StackPanel></Button>")]
    [InlineData("<ToggleButton AutomationProperties.Name=\"Bold\"><Image Source=\"a.png\"/></ToggleButton>")]
    [InlineData("<Menu><MenuItem AutomationProperties.Name=\"Open\"><MenuItem.Header><Image Source=\"a.png\"/></MenuItem.Header></MenuItem></Menu>")]
    [InlineData("<Expander AutomationProperties.Name=\"More\"><Expander.Header><Image Source=\"a.png\"/></Expander.Header></Expander>")]
    [InlineData("<Border AutomationProperties.AccessibilityView=\"Raw\"><Image Source=\"a.png\"/></Border>")]
    public void WhatANamedControlIsReadAsIsCoveredByItsName(string body) => Assert.DoesNotContain("WSA004", Ids(Window(body)));

    // ------------------------------------------------------------------ Helpers

    private static IReadOnlyList<XamlCodeAction> Actions(string marked, bool semantic = false, XamlAccessibilitySettings? settings = null, bool normalize = true)
    {
        if (normalize) marked = marked.ReplaceLineEndings("\n");
        int position = marked.IndexOf("$$", StringComparison.Ordinal);
        return XamlInspections.GetCodeActions(SourcePath, marked.Remove(position, 2), position, 3, default, new(settings ?? new(), semantic ? Fixture.Value : null));
    }

    private static IEnumerable<string> Titles(string marked, bool semantic = false, XamlAccessibilitySettings? settings = null) =>
        Actions(marked, semantic, settings).Select(action => action.Title);

    private static string Apply(string marked, string title, bool semantic = false, bool normalize = true)
    {
        if (normalize) marked = marked.ReplaceLineEndings("\n");
        var actions = Actions(marked, semantic, normalize: normalize);
        var action = Assert.Single(actions, action => action.Title == title);
        Assert.Equal(3, action.Edit.Version);
        var text = marked.Replace("$$", "", StringComparison.Ordinal);
        int end = text.Length;
        foreach (var edit in action.Edit.Edits.OrderByDescending(edit => edit.Start))
        {
            Assert.True(edit.Start + edit.Length <= end, "Edits must not overlap.");
            text = text.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.NewText);
            end = edit.Start;
        }
        Assert.True(XamlInspections.IsWellFormed(text, default), text);
        return text;
    }

    private static XamlResourceDocument Doc(string logical, string text, string kind = "Page") => new("C:/Project/" + logical, text, Assembly, logical, kind);

    private static CSharpCompilation CreateCompilation()
    {
        var wpf = Directory.GetFiles(WindowsDesktopReferences.Directory(), "*.dll");
        var names = wpf.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(path => !names.Contains(Path.GetFileName(path)))
            .Concat(wpf).Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToArray();
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
        return CSharpCompilation.Create("Shop", [CSharpSyntaxTree.ParseText("""
            namespace Shop.Controls
            {
                public class IconButton : System.Windows.Controls.Button { }
                public class Gauge : System.Windows.Controls.Control { }
            }
            namespace Shop.Views
            {
                public partial class Card : System.Windows.Window
                {
                    private void Open(object sender, System.Windows.RoutedEventArgs e) { }
                    private void Pressed(object sender, System.Windows.Input.MouseButtonEventArgs e) { }
                    private void DragStart(object sender, System.Windows.RoutedEventArgs e) { }
                    private void UsesSender(object sender, System.Windows.RoutedEventArgs e) { var image = (System.Windows.Controls.Image)sender; image.Opacity = 0.5; }
                    private void UsesRenamedSender(object source, System.Windows.RoutedEventArgs e) => System.Console.WriteLine(source);
                }
            }
            """)], references, options);
    }
}
