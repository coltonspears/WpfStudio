using System.Diagnostics;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;
using Xunit.Abstractions;

namespace WpfStudio.Workspace.Tests;

public sealed class XamlCleanupAnalyzerTests(ITestOutputHelper output)
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private static string ProjectPath(string name) => $"C:/S/{name}/{name}.csproj";
    private static XamlCleanupProject Exe(string name = "App", params string[] references) => new(ProjectPath(name), name, name, true, [.. references.Select(ProjectPath)]);
    private static XamlCleanupProject Library(string name, params string[] references) => new(ProjectPath(name), name, name, false, [.. references.Select(ProjectPath)]);

    private static XamlCleanupFile Xaml(string project, string relative, string? text, string kind = "Page") =>
        new($"C:/S/{project}/{relative}", text, [ProjectPath(project)], relative, kind);

    private static XamlCleanupFile Application(string body, string project = "App") =>
        Xaml(project, "App.xaml", $"<Application x:Class=\"App.App\" {Ns}><Application.Resources>{body}</Application.Resources></Application>", "ApplicationDefinition");

    private static XamlCleanupFile Window(string resources, string content, string name = "MainWindow.xaml", string project = "App") =>
        Xaml(project, name, $"<Window x:Class=\"App.MainWindow\" {Ns}><Window.Resources>{resources}</Window.Resources>{content}</Window>");

    private static XamlCleanupFile Dictionary(string project, string relative, string body) => Xaml(project, relative, $"<ResourceDictionary {Ns}>{body}</ResourceDictionary>");

    private static IReadOnlyList<XamlCleanupFinding> Analyze(IEnumerable<XamlCleanupProject> projects, IEnumerable<XamlCleanupFile> files, params string[] code) =>
        XamlCleanupAnalyzer.Analyze(new([.. projects], [.. files], XamlCleanupSources.Read(code, default), []), default).Findings;

    private static IReadOnlyList<XamlCleanupFinding> Analyze(params XamlCleanupFile[] files) => Analyze([Exe()], files);
    private static IEnumerable<XamlCleanupFinding> Of(IEnumerable<XamlCleanupFinding> findings, string kind) => findings.Where(finding => finding.Kind == kind);
    private static string[] Unused(IEnumerable<XamlCleanupFinding> findings) => [.. Of(findings, XamlCleanupKinds.UnusedResource).Select(finding => finding.Subject).Order()];

    [Fact]
    public void ReportsOnlyKeysNothingReaches()
    {
        var findings = Analyze(
            Application("<SolidColorBrush x:Key=\"Used\" Color=\"Red\"/><SolidColorBrush x:Key=\"Dynamic\" Color=\"Red\"/><SolidColorBrush x:Key=\"Code\" Color=\"Red\"/>"
                + "<Style x:Key=\"Base\" TargetType=\"Button\"/><Style x:Key=\"Derived\" TargetType=\"Button\" BasedOn=\"{StaticResource Base}\"/>"
                + "<BooleanToVisibilityConverter x:Key=\"Visible\"/><BooleanToVisibilityConverter x:Key=\"Idle\"/><SolidColorBrush x:Key=\"Unused\" Color=\"Red\"/>"
                + "<Style TargetType=\"TextBox\"/><Style x:Key=\"{x:Type CheckBox}\" TargetType=\"CheckBox\"/><DataTemplate DataType=\"{x:Type Button}\"/>"
                + "<SolidColorBrush x:Key=\"{ComponentResourceKey TypeInTargetAssembly={x:Type Button}, ResourceId=Themed}\" Color=\"Red\"/>"),
            Window("", "<StackPanel><Button Background=\"{StaticResource Used}\" Style=\"{StaticResource Derived}\"/><Border Background=\"{DynamicResource Dynamic}\"/>"
                + "<TextBlock Visibility=\"{Binding IsOpen, Converter={StaticResource Visible}}\"/></StackPanel>"));
        Assert.Equal(["Code", "Idle", "Unused"], Unused(findings));
        Assert.All(Of(findings, XamlCleanupKinds.UnusedResource), finding => Assert.Equal("Certain", finding.Confidence));
        Assert.Contains("Code", Unused(Analyze([Exe()], [Application("<SolidColorBrush x:Key=\"Code\" Color=\"Red\"/>")])));
        Assert.Empty(Unused(Analyze([Exe()], [Application("<SolidColorBrush x:Key=\"Code\" Color=\"Red\"/>")], "class A { void F() => FindResource(\"Code\"); }")));
        Assert.Empty(Unused(Analyze([Exe()], [Application("<SolidColorBrush x:Key=\"Code\" Color=\"Red\"/>")], "class A { void F() => Resources[$\"Code\"] = 1; }")));
        // A key in a comment does not protect it.
        Assert.Contains("Code", Unused(Analyze([Exe()], [Application("<SolidColorBrush x:Key=\"Code\" Color=\"Red\"/>")], "class A { // Code\n }")));
    }

    [Fact]
    public void AShadowedKeyCountsItsUsesAgainstTheNearerDeclaration()
    {
        var findings = Analyze(
            Application("<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Window("<SolidColorBrush x:Key=\"Accent\" Color=\"Blue\"/>", "<Button Background=\"{StaticResource Accent}\"/>"));
        var unused = Assert.Single(Of(findings, XamlCleanupKinds.UnusedResource));
        Assert.EndsWith("App.xaml", unused.Path);
        // A DynamicResource can reach either at run time.
        Assert.Empty(Unused(Analyze(
            Application("<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Window("<SolidColorBrush x:Key=\"Accent\" Color=\"Blue\"/>", "<Button Background=\"{DynamicResource Accent}\"/>"))));
    }

    [Fact]
    public void FollowsMergedDictionariesAcrossProjectsByPackUri()
    {
        var findings = Analyze([Exe("App", "Lib"), Library("Lib")],
        [
            Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"pack://application:,,,/Lib;component/Themes/Colors.xaml\"/>"
                + "<ResourceDictionary Source=\"/Styles.xaml\"/></ResourceDictionary.MergedDictionaries></ResourceDictionary>"),
            Dictionary("Lib", "Themes/Colors.xaml", "<SolidColorBrush x:Key=\"LibBrush\" Color=\"Red\"/><SolidColorBrush x:Key=\"LibSpare\" Color=\"Red\"/>"),
            Dictionary("App", "Styles.xaml", "<Style x:Key=\"Primary\" TargetType=\"Button\"><Setter Property=\"Foreground\" Value=\"{StaticResource LibBrush}\"/></Style>"),
            Window("", "<Button Style=\"{StaticResource Primary}\"/>"),
        ]);
        Assert.Equal(["LibSpare"], Unused(findings));
        Assert.Equal("Certain", Of(findings, XamlCleanupKinds.UnusedResource).Single().Confidence);
        Assert.Empty(Of(findings, XamlCleanupKinds.UnmergedDictionary));
    }

    [Fact]
    public void LibrariesNoProjectReferencesAndThemesAreOnlyLikely()
    {
        var findings = Analyze([Exe(), Library("Controls")],
        [
            Application(""),
            Dictionary("Controls", "Themes/Generic.xaml", "<SolidColorBrush x:Key=\"Spare\" Color=\"Red\"/><SolidColorBrush x:Key=\"Track\" Color=\"Red\"/>"
                + "<Style TargetType=\"Button\"><Setter Property=\"Template\"><Setter.Value><ControlTemplate><Border Background=\"{StaticResource Track}\"/></ControlTemplate></Setter.Value></Setter></Style>"),
        ]);
        var spare = Assert.Single(Of(findings, XamlCleanupKinds.UnusedResource));
        Assert.Equal("Spare", spare.Subject);
        Assert.Equal("Likely", spare.Confidence);
        Assert.Contains("consumers outside", spare.Reason);
        Assert.Contains("theme", spare.Reason);
        Assert.Empty(Of(findings, XamlCleanupKinds.UnmergedDictionary));
    }

    [Fact]
    public void ReportsADictionaryNothingMergesInsteadOfItsKeys()
    {
        var dark = Dictionary("App", "Themes/Dark.xaml", "<SolidColorBrush x:Key=\"Background\" Color=\"Black\"/>");
        var findings = Analyze(Application(""), dark);
        var dictionary = Assert.Single(findings);
        Assert.Equal(XamlCleanupKinds.UnmergedDictionary, dictionary.Kind);
        Assert.Equal("Likely", dictionary.Confidence);
        Assert.Equal(-1, dictionary.RemoveStart);
        // Theme switching code names the file, so its keys are looked at, but whatever loads it is not followed.
        var key = Assert.Single(Analyze([Exe()], [Application(""), dark], "class Themes { Uri Dark = new(\"/Themes/Dark.xaml\", UriKind.Relative); }"));
        Assert.Equal(XamlCleanupKinds.UnusedResource, key.Kind);
        Assert.Equal("Likely", key.Confidence);
        Assert.Contains("Dark.xaml is loaded by a path", key.Reason);
    }

    [Fact]
    public void ReportsStaticResourcesThatFailAtRunTime()
    {
        var forward = Window("", "<Button Background=\"{StaticResource Late}\"/><Grid><Grid.Resources><SolidColorBrush x:Key=\"Late\" Color=\"Red\"/></Grid.Resources></Grid>");
        Assert.Empty(Of(Analyze(forward), XamlCleanupKinds.WillFail));
        var late = Window("", "<Grid><Button Background=\"{StaticResource Late}\"/><Grid.Resources><SolidColorBrush x:Key=\"Late\" Color=\"Red\"/></Grid.Resources></Grid>");
        var failure = Assert.Single(Of(Analyze(Application(""), late), XamlCleanupKinds.WillFail));
        Assert.Equal("Certain", failure.Confidence);
        Assert.Equal("Late", failure.Subject);
        Assert.Contains("further down", failure.Reason);
        Assert.Contains("DynamicResource", failure.Fix);
        Assert.NotEqual(0, failure.RelatedLine);
        // A DynamicResource may refer to a key declared later.
        Assert.Empty(Of(Analyze(Application(""), Window("", "<Grid><Button Background=\"{DynamicResource Late}\"/><Grid.Resources><SolidColorBrush x:Key=\"Late\" Color=\"Red\"/></Grid.Resources></Grid>")), XamlCleanupKinds.WillFail));
        // Inside a resource the value loads later: still unsupported, but only Likely to fail.
        var deferred = Assert.Single(Of(Analyze(Application(""), Dictionary("App", "Styles.xaml", "<Style x:Key=\"S\" TargetType=\"Button\"><Setter Property=\"Background\" Value=\"{StaticResource B}\"/></Style><SolidColorBrush x:Key=\"B\" Color=\"Red\"/>")), XamlCleanupKinds.WillFail));
        Assert.Equal("Likely", deferred.Confidence);
    }

    [Fact]
    public void ReportsAKeyDeclaredOnlyInADictionaryMergedLater()
    {
        var findings = Analyze(
            Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Styles.xaml\"/><ResourceDictionary Source=\"Colors.xaml\"/>"
                + "</ResourceDictionary.MergedDictionaries></ResourceDictionary>"),
            Dictionary("App", "Styles.xaml", "<Style x:Key=\"S\" TargetType=\"Button\"><Setter Property=\"Background\" Value=\"{StaticResource Accent}\"/></Style>"),
            Dictionary("App", "Colors.xaml", "<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Window("", "<Button Style=\"{StaticResource S}\"/>"));
        var failure = Assert.Single(Of(findings, XamlCleanupKinds.WillFail));
        Assert.Equal("Likely", failure.Confidence);
        Assert.EndsWith("Styles.xaml", failure.Path);
        Assert.Contains("Colors.xaml", failure.Reason);
        // The use from a merged dictionary keeps the brush in use.
        Assert.Empty(Unused(findings));
    }

    [Fact]
    public void ReportsKeysHiddenInTheSameMergedSet()
    {
        var findings = Analyze(
            Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"A.xaml\"/><ResourceDictionary Source=\"B.xaml\"/>"
                + "</ResourceDictionary.MergedDictionaries></ResourceDictionary>"),
            Dictionary("App", "A.xaml", "<SolidColorBrush x:Key=\"Same\" Color=\"Red\"/><SolidColorBrush x:Key=\"Different\" Color=\"Red\"/>"),
            Dictionary("App", "B.xaml", "<SolidColorBrush  x:Key=\"Same\"  Color=\"Red\" /><SolidColorBrush x:Key=\"Different\" Color=\"Blue\"/>"),
            Window("", "<Button Background=\"{StaticResource Same}\" Foreground=\"{StaticResource Different}\"/>"));
        var duplicates = Of(findings, XamlCleanupKinds.DuplicateKey).OrderBy(finding => finding.Subject).ToArray();
        Assert.Equal(["Different", "Same"], duplicates.Select(finding => finding.Subject));
        // The later merged dictionary wins, so A's copies are the hidden ones.
        Assert.All(duplicates, finding =>
        {
            Assert.EndsWith("A.xaml", finding.Path);
            Assert.EndsWith("B.xaml", finding.RelatedPath);
        });
        Assert.False(duplicates[0].Identical);
        Assert.Equal(-1, duplicates[0].RemoveStart);
        Assert.True(duplicates[1].Identical);
        Assert.Contains("one can go", duplicates[1].Reason);
        Assert.True(duplicates[1].RemoveStart >= 0);
    }

    [Fact]
    public void AnIdenticalCopyIsNotRemovableWhenItsDictionaryIsAlsoUsedAlone()
    {
        var findings = Analyze(
            Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"A.xaml\"/><ResourceDictionary Source=\"B.xaml\"/>"
                + "</ResourceDictionary.MergedDictionaries></ResourceDictionary>"),
            Dictionary("App", "A.xaml", "<SolidColorBrush x:Key=\"Same\" Color=\"Red\"/>"),
            Dictionary("App", "B.xaml", "<SolidColorBrush x:Key=\"Same\" Color=\"Red\"/>"),
            Window("<ResourceDictionary Source=\"A.xaml\"/>", "<Button Background=\"{StaticResource Same}\"/>"));
        var duplicate = Assert.Single(Of(findings, XamlCleanupKinds.DuplicateKey));
        Assert.True(duplicate.Identical);
        Assert.Equal(-1, duplicate.RemoveStart);
    }

    [Fact]
    public void OppositeMergeOrdersNeverOfferEveryCopyForRemoval()
    {
        const string merged = "<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"{0}.xaml\"/><ResourceDictionary Source=\"{1}.xaml\"/>"
            + "</ResourceDictionary.MergedDictionaries></ResourceDictionary>";
        var findings = Analyze(
            Application(string.Format(merged, "A", "B")),
            Dictionary("App", "A.xaml", "<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Dictionary("App", "B.xaml", "<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Window(string.Format(merged, "B", "A"), "<Button Background=\"{StaticResource Accent}\"/>"));
        var duplicates = Of(findings, XamlCleanupKinds.DuplicateKey).ToArray();
        Assert.Equal(2, duplicates.Length);
        Assert.All(duplicates, duplicate => Assert.True(duplicate.Identical));
        // Either copy alone can go, but removing both would leave the window's lookup with nothing.
        Assert.Single(duplicates, duplicate => duplicate.RemoveStart >= 0);
    }

    [Fact]
    public void WhitespaceInsideValuesMakesCopiesDifferent()
    {
        IEnumerable<XamlCleanupFinding> Duplicates(string a, string b) => Of(Analyze(
            Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"A.xaml\"/><ResourceDictionary Source=\"B.xaml\"/>"
                + "</ResourceDictionary.MergedDictionaries></ResourceDictionary>"),
            Dictionary("App", "A.xaml", a), Dictionary("App", "B.xaml", b),
            Window("", "<Button ToolTip=\"{StaticResource Tip}\"/>")), XamlCleanupKinds.DuplicateKey);
        var attribute = Assert.Single(Duplicates("<ToolTip x:Key=\"Tip\" Content=\"Hello  world\"/>", "<ToolTip x:Key=\"Tip\" Content=\"Hello world\"/>"));
        Assert.False(attribute.Identical);
        Assert.Equal(-1, attribute.RemoveStart);
        Assert.False(Assert.Single(Duplicates("<ToolTip x:Key=\"Tip\">Hello  world</ToolTip>", "<ToolTip x:Key=\"Tip\">Hello world</ToolTip>")).Identical);
        Assert.False(Assert.Single(Duplicates("<ToolTip x:Key=\"Tip\"><![CDATA[a  b]]></ToolTip>", "<ToolTip x:Key=\"Tip\"><![CDATA[a b]]></ToolTip>")).Identical);
        // Layout between attributes and elements is not part of the value.
        Assert.True(Assert.Single(Duplicates("<ToolTip x:Key=\"Tip\"\n    Content=\"Hello  world\" >\n  </ToolTip>", "<ToolTip  x:Key=\"Tip\" Content=\"Hello  world\"></ToolTip>")).Identical);
    }

    [Fact]
    public void AKeyCodeReachesByIdentifierIsNotReported()
    {
        var app = Application("<SolidColorBrush x:Key=\"AccentBrush\" Color=\"Red\"/>");
        Assert.Empty(Unused(Analyze([Exe()], [app], "static class Keys { public const string AccentBrush = nameof(AccentBrush); }",
            "class A { object F() => FindResource(Keys.AccentBrush); }")));
    }

    private const string BrushesThenTheme = "<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Brushes.xaml\"/><ResourceDictionary Source=\"Theme.xaml\"/>"
        + "</ResourceDictionary.MergedDictionaries></ResourceDictionary>";

    private static XamlCleanupFinding HiddenAccent(IEnumerable<XamlCleanupFile> extra, string[] limits, params string[] code) =>
        Assert.Single(Of(XamlCleanupAnalyzer.Analyze(new([Exe()],
        [
            Application(BrushesThenTheme),
            Dictionary("App", "Brushes.xaml", "<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Dictionary("App", "Theme.xaml", "<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Window("", "<Button Background=\"{StaticResource Accent}\"/>"),
            .. extra,
        ], XamlCleanupSources.Read(code, default), limits), default).Findings, XamlCleanupKinds.DuplicateKey));

    [Fact]
    public void AHiddenCopyIsOnlyRemovableWhenTheAnalysisSawEveryUse()
    {
        var seen = HiddenAccent([], []);
        Assert.Equal(("Certain", true), (seen.Confidence, seen.RemoveStart >= 0));
        Assert.EndsWith("Brushes.xaml", seen.Path);

        var blind = new[]
        {
            HiddenAccent([], ["Popup could not be evaluated, so its XAML is not included"]),
            HiddenAccent([Xaml("App", "Popup.xaml", "<Window><Window.Resources><ResourceDictionary Source=\"Brushes.xaml\"/></Window.Resources>")], []),
            HiddenAccent([], [], "class Themes { Uri Brushes = new(\"Brushes.xaml\", UriKind.Relative); }"),
            HiddenAccent([], [], "class A { object F() => FindResource(\"Accent\"); }"),
        };
        Assert.All(blind, finding =>
        {
            Assert.Equal("Likely", finding.Confidence);
            Assert.Equal(-1, finding.RemoveStart);
            Assert.Contains("Not certain:", finding.Reason);
        });
    }

    [Fact]
    public void NothingTheAnalysisCannotFullySeeIsOfferedForRemoval()
    {
        // An unused resource that is only Likely, because of what the analysis could not see, has no removal.
        var library = Assert.Single(Of(Analyze([Exe(), Library("Controls")], [Application(""), Dictionary("Controls", "Colors.xaml", "<SolidColorBrush x:Key=\"Spare\" Color=\"Red\"/>"),
            Window("<ResourceDictionary Source=\"pack://application:,,,/Controls;component/Colors.xaml\"/>", "")]), XamlCleanupKinds.UnusedResource));
        Assert.Equal(("Likely", -1), (library.Confidence, library.RemoveStart));
        var unread = Assert.Single(Of(Analyze(Application("<SolidColorBrush x:Key=\"Spare\" Color=\"Red\"/>"), Xaml("App", "Locked.xaml", null)), XamlCleanupKinds.UnusedResource));
        Assert.Equal(-1, unread.RemoveStart);

        // A name is removable only when every file was read, and a template part is left to the control that looks it up.
        var window = Window("", "<StackPanel x:Name=\"Spare\"><ContentControl><ContentControl.Template><ControlTemplate><Border x:Name=\"Thumb\"/></ControlTemplate></ContentControl.Template></ContentControl></StackPanel>");
        var name = Assert.Single(Of(Analyze(window), XamlCleanupKinds.UnusedName));
        Assert.Equal("Spare", name.Subject);
        Assert.True(name.RemoveStart >= 0);
        Assert.Equal(-1, Assert.Single(Of(Analyze(window, Xaml("App", "Locked.xaml", null)), XamlCleanupKinds.UnusedName)).RemoveStart);
    }

    [Fact]
    public void ReportsNamesNothingRefersTo()
    {
        var findings = Analyze([Exe()],
        [
            Window("<Storyboard x:Key=\"Fade\"><DoubleAnimation Storyboard.TargetName=\"Animated\" Storyboard.TargetProperty=\"Opacity\" To=\"0\"/></Storyboard>",
                "<StackPanel x:Name=\"Spare\"><Border x:Name=\"Animated\"/><TextBox Name=\"Input\"/><TextBlock Text=\"{Binding Text, ElementName=Input}\"/>"
                + "<Button x:Name=\"Clicked\" Content=\"Go\"><Button.Style><Style TargetType=\"Button\"><Style.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\">"
                + "<Setter TargetName=\"Inner\" Property=\"Opacity\" Value=\"1\"/></Trigger></Style.Triggers></Style></Button.Style></Button>"
                + "<ContentControl><ContentControl.Template><ControlTemplate><Grid><Border x:Name=\"PART_Track\"/><Border x:Name=\"Inner\"/><Border x:Name=\"Looked\"/></Grid></ControlTemplate></ContentControl.Template></ContentControl>"
                + "<Label Target=\"{x:Reference Referenced}\"/><TextBox x:Name=\"Referenced\"/></StackPanel>"),
        ], "partial class MainWindow { void Go() { Clicked.Focus(); var part = GetTemplateChild(\"Looked\"); } }");
        Assert.Equal(["Spare"], Of(findings, XamlCleanupKinds.UnusedName).Select(finding => finding.Subject));
        Assert.All(Of(findings, XamlCleanupKinds.UnusedName), finding => Assert.Equal("Likely", finding.Confidence));
    }

    [Fact]
    public void ReportsUnusedAliasesAsCertain()
    {
        var text = $"<Window {Ns} xmlns:local=\"clr-namespace:App\" xmlns:spare=\"clr-namespace:App.Spare\"><local:Thing/></Window>";
        var finding = Assert.Single(Analyze(Xaml("App", "MainWindow.xaml", text)));
        Assert.Equal(XamlCleanupKinds.UnusedNamespace, finding.Kind);
        Assert.Equal("spare", finding.Subject);
        Assert.Equal("Certain", finding.Confidence);
        Assert.Equal($"<Window {Ns} xmlns:local=\"clr-namespace:App\"><local:Thing/></Window>", Remove(text, finding));
    }

    [Fact]
    public void WhatCouldNotBeReadMakesEveryFindingLikely()
    {
        var findings = Analyze(Application("<SolidColorBrush x:Key=\"Spare\" Color=\"Red\"/>"), Xaml("App", "Locked.xaml", null));
        var spare = Assert.Single(Of(findings, XamlCleanupKinds.UnusedResource));
        Assert.Equal("Likely", spare.Confidence);
        Assert.Contains("could not be read", spare.Reason);
        // Markup that does not parse could use any word in it.
        Assert.Empty(Unused(Analyze(Application("<SolidColorBrush x:Key=\"Spare\" Color=\"Red\"/>"), Xaml("App", "Broken.xaml", "<Window><Button Background=\"{StaticResource Spare}\"></Window>"))));
    }

    [Fact]
    public void ReportsOnlyInTheRequestedProjectButLooksForUsesEverywhere()
    {
        var files = new[]
        {
            Application("<SolidColorBrush x:Key=\"AppSpare\" Color=\"Red\"/>"),
            Dictionary("Lib", "Colors.xaml", "<SolidColorBrush x:Key=\"LibUsed\" Color=\"Red\"/><SolidColorBrush x:Key=\"LibSpare\" Color=\"Red\"/>"),
            Window("<ResourceDictionary Source=\"pack://application:,,,/Lib;component/Colors.xaml\"/>", "<Button Background=\"{StaticResource LibUsed}\"/>"),
        };
        var findings = XamlCleanupAnalyzer.Analyze(new([Exe("App", "Lib"), Library("Lib")], files, XamlCleanupSources.Read([], default), [], ProjectPath("Lib")), default).Findings;
        Assert.Equal(["LibSpare"], Unused(findings));
    }

    [Fact]
    public void RemovingAResourceKeepsTheFormattingAroundIt()
    {
        const string before = """
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <!-- Brushes -->
                <SolidColorBrush x:Key="Used" Color="Red"/>
                <SolidColorBrush x:Key="Spare" Color="Red"/>

                <!-- The old header colour, kept for the about box. -->
                <SolidColorBrush x:Key="Header"
                                 Color="Blue"/>

                <Style x:Key="Button" TargetType="Button">
                    <Setter Property="Background" Value="{StaticResource Used}"/>
                </Style>
            </ResourceDictionary>
            """;
        var dictionary = Xaml("App", "Styles.xaml", before);
        var findings = Analyze([Exe()], [Application("<ResourceDictionary Source=\"Styles.xaml\"/>"), dictionary], "class A { object B => FindResource(\"Button\"); }");
        Assert.Equal(["Header", "Spare"], Unused(findings));
        const string after = """
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <!-- Brushes -->
                <SolidColorBrush x:Key="Used" Color="Red"/>

                <Style x:Key="Button" TargetType="Button">
                    <Setter Property="Background" Value="{StaticResource Used}"/>
                </Style>
            </ResourceDictionary>
            """;
        Assert.Equal(after, XamlCleanupEdits.Apply(before, Of(findings, XamlCleanupKinds.UnusedResource).Select(finding => (finding.RemoveStart, finding.RemoveLength))));
    }

    [Fact]
    public void RemovingTheLastResourceBeforeAClosingTagLeavesNoBlankLine()
    {
        const string before = "<ResourceDictionary " + Ns + ">\r\n    <SolidColorBrush x:Key=\"Used\" Color=\"Red\"/>\r\n\r\n    <!-- spare -->\r\n    <SolidColorBrush x:Key=\"Spare\" Color=\"Red\"/>\r\n</ResourceDictionary>";
        var findings = Analyze([Exe()], [Application("<ResourceDictionary Source=\"Styles.xaml\"/>"), Xaml("App", "Styles.xaml", before)], "class A { object B => FindResource(\"Used\"); }");
        var spare = Assert.Single(Of(findings, XamlCleanupKinds.UnusedResource));
        Assert.Equal("<ResourceDictionary " + Ns + ">\r\n    <SolidColorBrush x:Key=\"Used\" Color=\"Red\"/>\r\n</ResourceDictionary>",
            XamlCleanupEdits.Apply(before, [(spare.RemoveStart, spare.RemoveLength)]));
    }

    [Fact]
    public void RemovingANameTakesOnlyTheAttribute()
    {
        const string before = "<Window " + Ns + ">\n    <Button x:Name=\"Spare\"\n            Content=\"Go\"/>\n</Window>";
        var finding = Assert.Single(Analyze(Xaml("App", "MainWindow.xaml", before)));
        Assert.Equal("<Window " + Ns + ">\n    <Button\n            Content=\"Go\"/>\n</Window>", Remove(before, finding));
    }

    [Fact]
    public void ARemovalInsideAnotherIsCoveredByIt()
    {
        Assert.Equal("ad", XamlCleanupEdits.Apply("abcd", [(1, 2), (2, 1), (1, 1)]));
        Assert.Equal("a", XamlCleanupEdits.Apply("abcd", [(1, 2), (2, 2)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => XamlCleanupEdits.Apply("abcd", [(3, 2)]));
    }

    [Fact]
    public void ReadsTwoThousandFilesQuickly()
    {
        var files = new List<XamlCleanupFile>
        {
            Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries>"
                + string.Concat(Enumerable.Range(0, 50).Select(i => $"<ResourceDictionary Source=\"Themes/Theme{i}.xaml\"/>"))
                + "</ResourceDictionary.MergedDictionaries></ResourceDictionary>"),
        };
        for (int i = 0; i < 50; i++)
            files.Add(Dictionary("App", $"Themes/Theme{i}.xaml", string.Concat(Enumerable.Range(0, 40).Select(k =>
                $"\n    <SolidColorBrush x:Key=\"Brush{i}_{k}\" Color=\"Red\"/>\n    <Style x:Key=\"Style{i}_{k}\" TargetType=\"Button\"><Setter Property=\"Background\" Value=\"{{StaticResource Brush{i}_{k}}}\"/></Style>"))));
        for (int i = 0; i < 1950; i++)
            files.Add(Window($"<SolidColorBrush x:Key=\"Local{i}\" Color=\"Red\"/>", "<StackPanel>" + string.Concat(Enumerable.Range(0, 20).Select(k =>
                $"\n  <Button x:Name=\"Button{i}_{k}\" Style=\"{{StaticResource Style{(i + k) % 50}_{k}}}\" Background=\"{{StaticResource Local{i}}}\" Content=\"{{Binding Name}}\"/>")) + "</StackPanel>",
                $"Views/View{i}.xaml"));
        var code = Enumerable.Range(0, 1950).Select(i => $"namespace App; public partial class View{i} {{ void Go() {{ Button{i}_0.Focus(); var s = \"text {i}\"; }} }}").ToArray();
        var clock = Stopwatch.StartNew();
        var findings = Analyze([Exe()], files, code);
        clock.Stop();
        output.WriteLine($"{files.Count} XAML files, {code.Length} C# files: {findings.Count} findings in {clock.ElapsedMilliseconds} ms");
        Assert.Equal(2001, files.Count);
        // Styles 20-39 of each theme are used by no view.
        Assert.Equal(50 * 20, Unused(findings).Count(key => key.StartsWith("Style", StringComparison.Ordinal)));
        Assert.DoesNotContain(Unused(findings), key => key.StartsWith("Local", StringComparison.Ordinal));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"took {clock.Elapsed}");
    }

    private static string Remove(string text, XamlCleanupFinding finding) => XamlCleanupEdits.Apply(text, [(finding.RemoveStart, finding.RemoveLength)]);
}
