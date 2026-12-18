using System.Text;
using WpfStudio.Core.Wpf.HotReload;

namespace WpfStudio.Core.Tests;

public sealed class XamlHotReloadDiffTests
{
    private const string Head = """<Window x:Class="Demo.MainWindow" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:d="http://schemas.microsoft.com/expression/blend/2008" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="d">""";

    private static string Window(string body) => Head + "\n" + body + "\n</Window>";

    [Fact]
    public void AChangedValueIsOneLiveChangeOnThatElement()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<StackPanel><Button x:Name="Save" Margin="4" Content="Save"/></StackPanel>"""),
            Window("""<StackPanel><Button x:Name="Save" Margin="8,2" Content="Save"/></StackPanel>"""));

        Assert.Equal(XamlHotReloadState.Ready, result.State);
        Assert.Empty(result.RestartReasons);
        var change = Assert.Single(result.Changes);
        Assert.Equal(("Button", "Save", "Margin", XamlLiveChangeKind.Set, "8,2"), (change.ElementType, change.ElementName, change.Property, change.Kind, change.Value));
        Assert.Equal(2, change.Element);
        Assert.Equal(2, change.Line);
        Assert.Equal("Margin = \"8,2\" on Button \"Save\"", change.Describe());
    }

    [Fact]
    public void AnAddedAttributeSetsAndARemovedOneClears()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<Grid><TextBlock Text="A" Foreground="Red"/></Grid>"""),
            Window("""<Grid><TextBlock Text="A" FontSize="20"/></Grid>"""));

        Assert.Empty(result.RestartReasons);
        Assert.Equal(2, result.Changes.Count);
        Assert.Contains(result.Changes, c => c is { Property: "FontSize", Kind: XamlLiveChangeKind.Set, Value: "20" });
        Assert.Contains(result.Changes, c => c is { Property: "Foreground", Kind: XamlLiveChangeKind.Clear, Value: null });
    }

    [Fact]
    public void IdenticalTextAndWhitespaceOrCommentEditsHaveNothingToApply()
    {
        string before = Window("""<Grid><TextBlock Text="A"/></Grid>""");
        Assert.Equal(XamlHotReloadState.NoChanges, XamlHotReloadDiff.Compare(before, before).State);
        var result = XamlHotReloadDiff.Compare(before, Window("""<Grid>  <!-- note -->  <TextBlock   Text="A" /></Grid>"""));
        Assert.Equal(XamlHotReloadState.NoChanges, result.State);
        Assert.Empty(result.Changes);
        Assert.Empty(result.RestartReasons);
    }

    [Fact]
    public void DesignTimeAttributesAreIgnored()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<Grid d:DesignWidth="300"><TextBlock d:Text="Sample"/></Grid>"""),
            Window("""<Grid d:DesignWidth="640" d:DesignHeight="480"><TextBlock/></Grid>"""));
        Assert.Equal(XamlHotReloadState.NoChanges, result.State);
        Assert.Empty(result.Changes);
        Assert.Empty(result.RestartReasons);
    }

    [Fact]
    public void ASiblingInsertedBeforeDoesNotShiftLaterMatches()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<StackPanel><TextBlock Text="One"/><TextBlock Text="Two"/><Button Content="Go" Margin="1"/></StackPanel>"""),
            Window("""<StackPanel><Border/><TextBlock Text="One"/><TextBlock Text="Two"/><Button Content="Go" Margin="2"/></StackPanel>"""));

        // The Border needs a restart; the Button is still the same Button and its margin still applies live.
        var reason = Assert.Single(result.RestartReasons);
        Assert.Equal("<Border> was added", reason.Reason);
        var change = Assert.Single(result.Changes);
        Assert.Equal(("Button", "Margin", "2"), (change.ElementType, change.Property, change.Value));
        Assert.Equal(4, change.Element);
    }

    [Fact]
    public void AnInsertedSiblingOfTheSameTypeIsTheAddedOne()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<StackPanel><TextBlock Text="One"/><TextBlock Text="Two"/></StackPanel>"""),
            Window("""<StackPanel><TextBlock Text="Zero"/><TextBlock Text="One"/><TextBlock Text="Two"/></StackPanel>"""));

        // The unchanged siblings anchor the alignment, so the new first one is the addition and nothing is applied to the others.
        var reason = Assert.Single(result.RestartReasons);
        Assert.Equal(("<TextBlock> was added", 2), (reason.Reason, reason.Line));
        Assert.Empty(result.Changes);
    }

    [Fact]
    public void ARemovedElementNeedsARestartAndDoesNotDisturbItsSiblings()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<StackPanel><Image/><Button Content="Go"/></StackPanel>"""),
            Window("""<StackPanel><Button Content="Stop"/></StackPanel>"""));

        Assert.Equal("<Image> was removed", Assert.Single(result.RestartReasons).Reason);
        var change = Assert.Single(result.Changes);
        Assert.Equal(("Content", "Stop"), (change.Property, change.Value));
    }

    [Fact]
    public void NamedElementsAreMatchedWhereTheyMovedAndTheMoveNeedsARestart()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<Grid><StackPanel x:Name="Left"><Button x:Name="Ok" Content="OK"/></StackPanel><StackPanel x:Name="Right"/></Grid>"""),
            Window("""<Grid><StackPanel x:Name="Left"/><StackPanel x:Name="Right"><Button x:Name="Ok" Content="Fine"/></StackPanel></Grid>"""));

        Assert.Contains(result.RestartReasons, r => r.Reason == "<Button> \"Ok\" moved");
        Assert.DoesNotContain(result.RestartReasons, r => r.Reason.Contains("added") || r.Reason.Contains("removed"));
        var change = Assert.Single(result.Changes);
        Assert.Equal(("Ok", "Content", "Fine"), (change.ElementName, change.Property, change.Value));
    }

    [Fact]
    public void SwappingNamedSiblingsIsAMove()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<StackPanel><Button x:Name="A"/><Button x:Name="B"/></StackPanel>"""),
            Window("""<StackPanel><Button x:Name="B"/><Button x:Name="A"/></StackPanel>"""));

        Assert.Single(result.RestartReasons, r => r.Reason.EndsWith("moved", StringComparison.Ordinal));
        Assert.Empty(result.Changes);
    }

    [Fact]
    public void AttachedPropertiesKeepTheirOwnerAndAnOwnQualifiedNameDropsIt()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<Grid><Button Grid.Row="0" Button.Background="Red"/></Grid>"""),
            Window("""<Grid><Button Grid.Row="1" Button.Background="Blue"/></Grid>"""));

        Assert.Empty(result.RestartReasons);
        Assert.Contains(result.Changes, c => c is { Property: "Grid.Row", Value: "1" });
        Assert.Contains(result.Changes, c => c is { Property: "Background", Value: "Blue" });
    }

    [Fact]
    public void PlainTextPropertyElementsAreValuesOfTheirOwner()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<Grid><TextBlock><TextBlock.Text>Hello   there</TextBlock.Text></TextBlock></Grid>"""),
            Window("<Grid><TextBlock><TextBlock.Text>\n    Goodbye\n  </TextBlock.Text></TextBlock></Grid>"));

        Assert.Empty(result.RestartReasons);
        var change = Assert.Single(result.Changes);
        Assert.Equal(("TextBlock", "Text", "Goodbye"), (change.ElementType, change.Property, change.Value));
    }

    [Fact]
    public void APropertyElementHoldingObjectsComparesThoseObjects()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<Grid><Grid.RowDefinitions><RowDefinition Height="Auto"/></Grid.RowDefinitions></Grid>"""),
            Window("""<Grid><Grid.RowDefinitions><RowDefinition Height="2*"/><RowDefinition/></Grid.RowDefinitions></Grid>"""));

        Assert.Equal("<RowDefinition> was added", Assert.Single(result.RestartReasons).Reason);
        var change = Assert.Single(result.Changes);
        Assert.Equal(("RowDefinition", "Height", "2*"), (change.ElementType, change.Property, change.Value));
    }

    [Fact]
    public void PrefixesAreComparedByNamespaceNotBySpelling()
    {
        const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var result = XamlHotReloadDiff.Compare(
            $"""<Window xmlns="{Presentation}" xmlns:local="clr-namespace:Demo"><local:Card Title="A"/></Window>""",
            $"""<w:Window xmlns:w="{Presentation}" xmlns:app="clr-namespace:Demo"><app:Card Title="B"/></w:Window>""");

        Assert.Empty(result.RestartReasons);
        var change = Assert.Single(result.Changes);
        Assert.Equal(("Card", "Title", "B"), (change.ElementType, change.Property, change.Value));

        var moved = XamlHotReloadDiff.Compare(
            $"""<Window xmlns="{Presentation}" xmlns:local="clr-namespace:Demo"><local:Card/></Window>""",
            $"""<Window xmlns="{Presentation}" xmlns:local="clr-namespace:Other"><local:Card/></Window>""");
        Assert.Contains(moved.RestartReasons, r => r.Reason == "<Card> was added");
    }

    [Fact]
    public void MarkupExtensionsNeedARestartExceptNullAndEscapedText()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<StackPanel><TextBlock Text="A" Tag="t" ToolTip="x" Foreground="{StaticResource Accent}" Background="Red" Width="10"/></StackPanel>"""),
            Window("""<StackPanel><TextBlock Text="{Binding Name}" Tag="{x:Null}" ToolTip="{}{literal}" Foreground="{StaticResource Muted}" Background="{DynamicResource Back}" Width="20"/></StackPanel>"""));

        Assert.Contains(result.RestartReasons, r => r.Reason == "Text on <TextBlock> now uses {Binding}");
        Assert.Contains(result.RestartReasons, r => r.Reason.StartsWith("Foreground on <TextBlock> now refers to the resource \"Muted\"", StringComparison.Ordinal));
        Assert.Contains(result.RestartReasons, r => r.Reason == "Background on <TextBlock> now uses {DynamicResource}");
        Assert.Contains(result.Changes, c => c is { Property: "Tag", Kind: XamlLiveChangeKind.SetNull, Value: null });
        Assert.Contains(result.Changes, c => c is { Property: "ToolTip", Kind: XamlLiveChangeKind.Set, Value: "{literal}" });
        Assert.Contains(result.Changes, c => c is { Property: "Width", Value: "20" });
        Assert.Equal(3, result.Changes.Count);
    }

    [Fact]
    public void ALiteralReplacingABindingAppliesLive()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<Grid><TextBlock Text="{Binding Name}"/></Grid>"""),
            Window("""<Grid><TextBlock Text="Fixed"/></Grid>"""));
        Assert.Empty(result.RestartReasons);
        Assert.Equal("Fixed", Assert.Single(result.Changes).Value);
    }

    [Fact]
    public void EventsDirectivesTemplatesStylesAndResourcesNeedARestart()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""
                <Window.Resources><SolidColorBrush x:Key="Accent" Color="Red"/></Window.Resources>
                <Grid>
                  <Button x:Name="Go" Click="OnGo" Content="Go">
                    <Button.Style><Style TargetType="Button"><Setter Property="Margin" Value="1"/></Style></Button.Style>
                  </Button>
                  <ContentControl><ContentControl.ContentTemplate><DataTemplate><TextBlock Text="A"/></DataTemplate></ContentControl.ContentTemplate></ContentControl>
                  <TextBlock d:Text="design" x:Uid="T1">Plain</TextBlock>
                </Grid>
                """),
            Window("""
                <Window.Resources><SolidColorBrush x:Key="Accent" Color="Blue"/></Window.Resources>
                <Grid>
                  <Button x:Name="Go" Click="OnGoFaster" Content="Go">
                    <Button.Style><Style TargetType="Button"><Setter Property="Margin" Value="2"/></Style></Button.Style>
                  </Button>
                  <ContentControl><ContentControl.ContentTemplate><DataTemplate><TextBlock Text="B"/></DataTemplate></ContentControl.ContentTemplate></ContentControl>
                  <TextBlock d:Text="other design" x:Uid="T2">Changed</TextBlock>
                </Grid>
                """));

        Assert.Empty(result.Changes);
        var reasons = result.RestartReasons.Select(r => r.Reason).ToArray();
        Assert.Contains("A change inside resources (<Window.Resources>)", reasons);
        Assert.Contains("The Click event handler on <Button> changed", reasons);
        Assert.Contains("A change inside a template or style (<Button.Style>)", reasons);
        Assert.Contains("A change inside a template or style (<ContentControl.ContentTemplate>)", reasons);
        Assert.Contains("x:Uid on <TextBlock> changed", reasons);
        Assert.Contains("The text inside <TextBlock> changed", reasons);
        // Design-time values never reach the running application: d:Text is no reason at all.
        Assert.DoesNotContain(reasons, r => r.Contains("d:", StringComparison.Ordinal));
    }

    [Fact]
    public void ARenamedElementNeedsARestart()
    {
        var result = XamlHotReloadDiff.Compare(
            Window("""<Grid><Button x:Name="Ok"/></Grid>"""),
            Window("""<Grid><Button x:Name="Okay"/></Grid>"""));
        Assert.Equal("x:Name on <Button> changed", Assert.Single(result.RestartReasons).Reason);
    }

    [Theory]
    [InlineData("""<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Grid><Button Margin="4""")]
    [InlineData("""<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Grid><Button Margin="4"></Grid></Window>""")]
    [InlineData("""<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Grid><Button Margin=4/></Grid></Window>""")]
    [InlineData("")]
    [InlineData("<")]
    public void TextThatDoesNotParseHasNothingToApplyYet(string typing)
    {
        var result = XamlHotReloadDiff.Compare(Window("""<Grid><Button Margin="4"/></Grid>"""), typing);
        Assert.Equal(XamlHotReloadState.NotReady, result.State);
        Assert.Empty(result.Changes);
        Assert.Empty(result.RestartReasons);
        Assert.False(string.IsNullOrEmpty(result.Status));
    }

    [Fact]
    public void ADifferentRootNeedsARestartAndNothingElse()
    {
        var result = XamlHotReloadDiff.Compare(Window("<Grid/>"), Head.Replace("Demo.MainWindow", "Demo.Other") + "<Grid/></Window>");
        Assert.Equal("The root element changed", Assert.Single(result.RestartReasons).Reason);
        Assert.Empty(result.Changes);
    }

    [Fact]
    public void AFiveThousandLineFileIsComparedInWorkProportionalToItsSize()
    {
        var body = new StringBuilder("<StackPanel>\n");
        for (int i = 0; i < 4998; i++) body.Append("  <TextBlock Text=\"Row ").Append(i).Append("\" Margin=\"1\" Grid.Row=\"").Append(i % 7).Append("\"/>\n");
        body.Append("</StackPanel>");
        string before = Window(body.ToString());
        string after = before.Replace("Text=\"Row 2500\" Margin=\"1\"", "Text=\"Row 2500\" Margin=\"3\"", StringComparison.Ordinal);
        Assert.True(before.Split('\n').Length >= 5000);

        var result = XamlHotReloadDiff.Compare(before, after);

        var change = Assert.Single(result.Changes);
        Assert.Equal(("Margin", "3"), (change.Property, change.Value));
        Assert.Equal(2503, change.Line);
        // About five steps per element and attribute on each side; an accidental quadratic alignment would be millions.
        Assert.InRange(result.Work, 1, 120_000);

        // Inserting a row near the top still aligns linearly: shared ends are trimmed before any exact alignment.
        string inserted = after.Replace("<StackPanel>\n", "<StackPanel>\n  <Separator/>\n", StringComparison.Ordinal);
        var shifted = XamlHotReloadDiff.Compare(before, inserted);
        Assert.Single(shifted.RestartReasons);
        Assert.Single(shifted.Changes);
        Assert.InRange(shifted.Work, 1, 120_000);
    }
}

public sealed class XamlHotReloadDocumentTests
{
    private const string Head = """<Window x:Class="Demo.MainWindow" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">""";
    private static string Window(string body) => Head + "\n" + body + "\n</Window>";

    [Fact]
    public void ChangesAreOfferedUntilMarkedAppliedThenUndoneWithAReset()
    {
        var document = new XamlHotReloadDocument(Window("""<Grid><Button Margin="4"/></Grid>"""));

        var first = document.Update(Window("""<Grid><Button Margin="8"/></Grid>"""));
        var change = Assert.Single(first.Changes);
        Assert.Equal((XamlLiveChangeKind.Set, "8"), (change.Kind, change.Value));

        // Rejected by the running application: not marked, so the next edit offers it again.
        Assert.Single(document.Update(Window("""<Grid><Button Margin="8" /></Grid>""")).Changes);
        document.MarkApplied(change);
        Assert.Equal(XamlHotReloadState.NoChanges, document.Update(Window("""<Grid><Button Margin="8"/></Grid>""")).State);
        Assert.Equal(1, document.AppliedCount);

        var undone = Assert.Single(document.Update(Window("""<Grid><Button Margin="4"/></Grid>""")).Changes);
        Assert.Equal(XamlLiveChangeKind.Reset, undone.Kind);
        document.MarkApplied(undone);
        Assert.Equal(0, document.AppliedCount);
    }

    [Fact]
    public void AnAttributeAddedByHotReloadIsTakenBackWhenRemoved()
    {
        var document = new XamlHotReloadDocument(Window("""<Grid><Button/></Grid>"""));
        var added = Assert.Single(document.Update(Window("""<Grid><Button Opacity="0.5"/></Grid>""")).Changes);
        document.MarkApplied(added);

        var result = document.Update(Window("""<Grid><Button/></Grid>"""));
        var removed = Assert.Single(result.Changes);
        Assert.Equal(("Opacity", XamlLiveChangeKind.Reset), (removed.Property, removed.Kind));
        Assert.Empty(result.RestartReasons);
    }

    [Fact]
    public void RemovingAValueTheAppStartedWithNeedsARestart()
    {
        var document = new XamlHotReloadDocument(Window("""<Grid><Button Opacity="0.5"/></Grid>"""));
        var result = document.Update(Window("""<Grid><Button/></Grid>"""));
        Assert.Empty(result.Changes);
        Assert.Equal("Removing Opacity from <Button> takes effect after a restart", Assert.Single(result.RestartReasons).Reason);
    }

    [Fact]
    public void RestartReasonsDescribeTheDifferenceFromLaunchAndGoAwayWhenUndone()
    {
        string launch = Window("""<StackPanel><Button Content="A"/></StackPanel>""");
        var document = new XamlHotReloadDocument(launch);

        var added = document.Update(Window("""<StackPanel><Button Content="A"/><Button Content="B"/></StackPanel>"""));
        Assert.Equal("<Button> was added", Assert.Single(added.RestartReasons).Reason);

        // A later value edit elsewhere still reports the pending structural change, and applies the value.
        var later = document.Update(Window("""<StackPanel><Button Content="Z"/><Button Content="B"/></StackPanel>"""));
        Assert.Single(later.RestartReasons);
        var change = Assert.Single(later.Changes);
        Assert.Equal((0 + 2, "Z"), (change.Element, change.Value));

        var undone = document.Update(Window("""<StackPanel><Button Content="Z"/></StackPanel>"""));
        Assert.Empty(undone.RestartReasons);
    }

    [Fact]
    public void TextThatDoesNotParseLeavesTheStateAlone()
    {
        var document = new XamlHotReloadDocument(Window("""<Grid><Button Margin="4"/></Grid>"""));
        Assert.Equal(XamlHotReloadState.NotReady, document.Update(Window("""<Grid><Button Margin="8"</Grid>""")).State);
        Assert.Single(document.Update(Window("""<Grid><Button Margin="8"/></Grid>""")).Changes);

        var broken = new XamlHotReloadDocument("<Window>");
        Assert.False(broken.CanMap);
        Assert.Equal(XamlHotReloadState.NotReady, broken.Update(Window("<Grid/>")).State);
        Assert.Null(broken.FindElement(1, 1, "System.Windows.Window", null));
    }

    [Fact]
    public void RunningObjectsMapToLaunchElementsByTheirSourcePosition()
    {
        string launch = Window("""
            <Grid>
              <Button x:Name="Save" Margin="4"/>
            </Grid>
            """);
        var document = new XamlHotReloadDocument(launch);

        Assert.Equal(0, document.FindElement(1, 1, "Demo.MainWindow", null));
        Assert.Equal(0, document.FindElement(1, 2, "System.Windows.Window", null));
        Assert.Equal(1, document.FindElement(2, 2, "System.Windows.Controls.Grid", null));
        Assert.Equal(2, document.FindElement(3, 4, "System.Windows.Controls.Button", "Save"));
        Assert.Equal(2, document.FindElement(3, 3, "System.Windows.Controls.Button", ""));
        Assert.Null(document.FindElement(3, 4, "System.Windows.Controls.Button", "Other"));
        Assert.Null(document.FindElement(3, 4, "System.Windows.Controls.TextBox", "Save"));
        Assert.Null(document.FindElement(3, 9, "System.Windows.Controls.Button", "Save"));
        Assert.Null(document.FindElement(99, 1, "System.Windows.Controls.Button", null));
        Assert.Null(document.FindElement(1, 9999, "Demo.MainWindow", null));
    }

    [Fact]
    public void ALiveChangeNamesTheLaunchElementEvenAfterStructuralEdits()
    {
        var document = new XamlHotReloadDocument(Window("""<StackPanel><TextBlock Text="a"/><Button x:Name="Go" Margin="1"/></StackPanel>"""));
        var result = document.Update(Window("""<StackPanel><Image/><Image/><TextBlock Text="a"/><Button x:Name="Go" Margin="2"/></StackPanel>"""));
        var change = Assert.Single(result.Changes);
        Assert.Equal(3, change.Element);
        Assert.Equal(3, document.FindElement(2, 34, "System.Windows.Controls.Button", "Go"));
    }
}
