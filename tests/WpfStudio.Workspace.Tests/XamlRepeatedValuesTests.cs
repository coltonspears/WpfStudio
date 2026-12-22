using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;
using Kinds = WpfStudio.Contracts.XamlRepeatedValueKinds;
using ValueType = WpfStudio.Workspace.Xaml.XamlValueNormalizer.ValueType;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The repeated-values search and its edits, on markup alone: normal forms, thresholds, matching to resources the places can reach,
/// what a target cannot serve, key names, and the text each edit writes.
/// </summary>
public sealed class XamlRepeatedValuesTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private static string ProjectPath(string name) => $"/work/{name}/{name}.csproj";
    private static XamlCleanupProject Exe(string name = "App", params string[] references) => new(ProjectPath(name), name, name, true, [.. references.Select(ProjectPath)]);
    private static XamlCleanupProject Library(string name) => new(ProjectPath(name), name, name, false, []);

    private static XamlCleanupFile Xaml(string project, string relative, string? text, string kind = "Page") =>
        new($"/work/{project}/{relative}", text, [ProjectPath(project)], relative, kind);

    private static XamlCleanupFile Application(string body, string project = "App") =>
        Xaml(project, "App.xaml", $"<Application x:Class=\"App.App\" {Ns}>\n<Application.Resources>{body}</Application.Resources>\n</Application>", "ApplicationDefinition");

    private static XamlCleanupFile Window(string content, string name = "MainWindow.xaml", string project = "App", string resources = "") =>
        Xaml(project, name, $"<Window x:Class=\"App.MainWindow\" {Ns}>\n{(resources.Length > 0 ? $"<Window.Resources>{resources}</Window.Resources>\n" : "")}<StackPanel>\n{content}\n</StackPanel>\n</Window>");

    private static XamlCleanupFile Dictionary(string project, string relative, string body) => Xaml(project, relative, $"<ResourceDictionary {Ns}>\n{body}\n</ResourceDictionary>");
    private const string MergeColors = "<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Themes/Colors.xaml\"/></ResourceDictionary.MergedDictionaries></ResourceDictionary>";

    private static IReadOnlyList<XamlRepeatedValueGroup> Find(IEnumerable<XamlCleanupProject> projects, IEnumerable<XamlCleanupFile> files, int minimum = 4) =>
        XamlRepeatedValues.Find(new([.. projects], [.. files], XamlCleanupSources.Read([], default), []), minimum, 300, default).Groups;

    private static IReadOnlyList<XamlRepeatedValueGroup> Find(params XamlCleanupFile[] files) => Find([Exe()], files);
    private static string Repeat(string element, int count) => string.Join("\n", Enumerable.Repeat(element, count));

    private static XamlRefactoringResult Edit(XamlRepeatedValueGroup group, string target, string? key, IEnumerable<XamlCleanupFile> files, IEnumerable<int>? occurrences = null, bool dynamic = false)
    {
        var texts = files.ToDictionary(file => Path.GetFullPath(file.Path), file => file.Text!, StringComparer.OrdinalIgnoreCase);
        return XamlRefactorings.ApplyRepeatedValues(new(group, [.. occurrences ?? Enumerable.Range(0, group.Occurrences.Count)], target, key, dynamic, []),
            path => texts.TryGetValue(Path.GetFullPath(path), out var text) ? (text, 0) : null);
    }

    /// <summary>The text of <paramref name="file"/> after the edit.</summary>
    private static string After(XamlRefactoringResult result, XamlCleanupFile file)
    {
        Assert.Null(result.Error);
        var edits = Assert.Single(result.Edit!.Documents, document => Path.GetFullPath(document.Path) == Path.GetFullPath(file.Path));
        return XamlRefactorings.ApplyEdits(file.Text!, edits.Edits);
    }

    // ------------------------------------------------------------------ Normal forms

    [Theory]
    [InlineData(ValueType.Brush, "#abc", "#FFAABBCC")]
    [InlineData(ValueType.Brush, "#AABBCC", "#FFAABBCC")]
    [InlineData(ValueType.Brush, " #ffaabbcc ", "#FFAABBCC")]
    [InlineData(ValueType.Color, "#8abc", "#88AABBCC")]
    [InlineData(ValueType.Brush, "Red", "#FFFF0000")]
    [InlineData(ValueType.Brush, "red", "#FFFF0000")]
    [InlineData(ValueType.Brush, "#FFFF0000", "#FFFF0000")]
    [InlineData(ValueType.Thickness, "8", "8,8,8,8")]
    [InlineData(ValueType.Thickness, "8,8", "8,8,8,8")]
    [InlineData(ValueType.Thickness, "8 8 8 8", "8,8,8,8")]
    [InlineData(ValueType.Thickness, "8,4", "8,4,8,4")]
    [InlineData(ValueType.Thickness, "8, 4, 8, 4", "8,4,8,4")]
    [InlineData(ValueType.Thickness, "1.50,2", "1.5,2,1.5,2")]
    [InlineData(ValueType.CornerRadius, "4", "4,4,4,4")]
    [InlineData(ValueType.Double, "13", "13")]
    [InlineData(ValueType.Double, "13.0", "13")]
    [InlineData(ValueType.Double, "1e1", "10")]
    [InlineData(ValueType.FontFamily, "Segoe UI", "segoe ui")]
    [InlineData(ValueType.FontFamily, "segoe  UI,Arial", "segoe ui, arial")]
    [InlineData(ValueType.Duration, "0:0:0.2", "00:00:00.2000000")]
    [InlineData(ValueType.Duration, "00:00:00.200", "00:00:00.2000000")]
    public void EqualValuesHaveOneNormalForm(ValueType type, string text, string expected) =>
        Assert.Equal(expected, XamlValueNormalizer.Normalize(type, text));

    [Theory]
    [InlineData(ValueType.Brush, "#abcde")]
    [InlineData(ValueType.Brush, "Bluish")]
    [InlineData(ValueType.Brush, "ControlText")]
    [InlineData(ValueType.Brush, "{StaticResource Accent}")]
    [InlineData(ValueType.Thickness, "1,2,3")]
    [InlineData(ValueType.Thickness, "a")]
    [InlineData(ValueType.CornerRadius, "1,2")]
    [InlineData(ValueType.Double, "Auto")]
    [InlineData(ValueType.Double, "*")]
    [InlineData(ValueType.Double, "NaN")]
    [InlineData(ValueType.Duration, "Forever")]
    [InlineData(ValueType.Duration, "1")]
    public void WhatWpfWouldNotReadThatWayIsNotNormalized(ValueType type, string text) => Assert.Null(XamlValueNormalizer.Normalize(type, text));

    [Fact]
    public void ZeroAndTransparentAreTrivial()
    {
        Assert.True(XamlValueNormalizer.IsTrivial(ValueType.Thickness, XamlValueNormalizer.Normalize(ValueType.Thickness, "0")!));
        Assert.True(XamlValueNormalizer.IsTrivial(ValueType.Brush, XamlValueNormalizer.Normalize(ValueType.Brush, "Transparent")!));
        Assert.True(XamlValueNormalizer.IsTrivial(ValueType.Double, XamlValueNormalizer.Normalize(ValueType.Double, "0.0")!));
        Assert.False(XamlValueNormalizer.IsTrivial(ValueType.Thickness, XamlValueNormalizer.Normalize(ValueType.Thickness, "0,1")!));
        Assert.Equal("#2D2D30", XamlValueNormalizer.Display(ValueType.Brush, "#FF2D2D30", "#2d2d30"));
        Assert.Equal("8,4", XamlValueNormalizer.Display(ValueType.Thickness, "8,4,8,4", "8 4"));
        Assert.Equal("200 ms", XamlValueNormalizer.Display(ValueType.Duration, "00:00:00.2000000", "0:0:0.2"));
        Assert.Equal("1.5 s", XamlValueNormalizer.Display(ValueType.Duration, "00:00:01.5000000", "0:0:1.5"));
    }

    [Theory]
    [InlineData(Kinds.Color, ValueType.Brush, "Background", "#FF2D2D30", "#2D2D30", "Background2D2D30Brush")]
    [InlineData(Kinds.Color, ValueType.Brush, "Foreground", "#FFFFFFFF", "White", "WhiteBrush")]
    [InlineData(Kinds.Color, ValueType.Color, "Color", "#FF2D2D30", "#2D2D30", "Color2D2D30Color")]
    [InlineData(Kinds.Thickness, ValueType.Thickness, "Margin", "8,4,8,4", "8,4", "Margin8_4")]
    [InlineData(Kinds.Thickness, ValueType.Thickness, "Margin", "-4,0,-4,0", "-4,0", "Margin-4_0")]
    [InlineData(Kinds.FontSize, ValueType.Double, "FontSize", "13", "13", "FontSize13")]
    [InlineData(Kinds.Size, ValueType.Double, "Width", "120", "120", "Width120")]
    [InlineData(Kinds.FontFamily, ValueType.FontFamily, "FontFamily", "segoe ui, arial", "Segoe UI, Arial", "SegoeUIFont")]
    [InlineData(Kinds.Duration, ValueType.Duration, "Duration", "00:00:00.2000000", "0:0:0.2", "Duration200ms")]
    public void KeysComeFromThePropertyAndTheValue(string kind, ValueType type, string property, string normalized, string sample, string expected)
    {
        var key = XamlValueNormalizer.SuggestKey(kind, type, property, normalized, sample);
        Assert.Equal(expected, key);
        Assert.Null(XamlResourceKeys.Problem(key, "App.xaml", []));
    }

    // ------------------------------------------------------------------ Grouping

    [Fact]
    public void AValueIsReportedFromTheMinimumOnAndNeverForZeroAutoOrStar()
    {
        var three = Find(Window(Repeat("<Border Margin=\"8\"/>", 3)));
        Assert.DoesNotContain(three, group => group.Kind == Kinds.Thickness);
        Assert.Contains(Find([Exe()], [Window(Repeat("<Border Margin=\"8\"/>", 3))], minimum: 3), group => group.Kind == Kinds.Thickness);

        // Spelled four ways, it is one value.
        var groups = Find(Window("<Border Margin=\"8\"/><Border Margin=\"8,8\"/><Border Margin=\"8 8 8 8\"/><Border Padding=\"8,8,8,8\"/>"
            + Repeat("<Border Margin=\"0\" Width=\"Auto\" Background=\"Transparent\"/>", 6) + Repeat("<ColumnDefinition Width=\"120\"/>", 5)));
        var margin = Assert.Single(groups);
        Assert.Equal((Kinds.Thickness, "8,8,8,8", "8", 4), (margin.Kind, margin.Value, margin.Display, margin.Occurrences.Count));
        Assert.Equal(["Margin", "Margin", "Margin", "Padding"], margin.Occurrences.Select(occurrence => occurrence.Property));
        Assert.Equal("Margin8", margin.SuggestedKey);
        Assert.Equal(3, margin.Occurrences[0].Line);
    }

    [Fact]
    public void ColoursOfOneValueGroupTogetherAndSortByOccurrences()
    {
        var groups = Find(Window(Repeat("<Border Background=\"#2d2d30\"/>", 2) + Repeat("<TextBlock Foreground=\"#FF2D2D30\"/>", 3)
            + Repeat("<TextBlock FontSize=\"13\"/>", 4) + "<GradientStop Color=\"#2D2D30\"/>"));
        Assert.Equal([Kinds.Color, Kinds.FontSize], groups.Select(group => group.Kind));
        Assert.Equal((6, "#2D2D30"), (groups[0].Occurrences.Count, groups[0].Display));
        Assert.Null(groups[0].ResourceKey);
    }

    [Fact]
    public void AResourceThatDefinesAValueIsNotAnOccurrenceButAStyleThatUsesOneIs()
    {
        var groups = Find(
            Dictionary("App", "Themes/Dark.xaml", Repeat("<SolidColorBrush x:Key=\"A\" Color=\"#FF2D2D30\"/>", 1) + "<SolidColorBrush x:Key=\"B\" Color=\"#FF2D2D30\"/>"
                + "<LinearGradientBrush x:Key=\"G\"><GradientStop Color=\"#FF2D2D30\"/><GradientStop Color=\"#FF2D2D30\"/></LinearGradientBrush>"
                + "<Color x:Key=\"C\">#FF2D2D30</Color><Thickness x:Key=\"T\">8</Thickness>"),
            Dictionary("App", "Themes/Light.xaml", "<SolidColorBrush x:Key=\"A\" Color=\"#FF2D2D30\"/><SolidColorBrush x:Key=\"B\" Color=\"#FF2D2D30\"/>"));
        Assert.Empty(groups);

        var styles = Find(Dictionary("App", "Styles.xaml", Repeat("<Style x:Key=\"S\" TargetType=\"Border\"><Setter Property=\"Border.Padding\" Value=\"6\"/></Style>", 4)));
        var padding = Assert.Single(styles);
        Assert.Equal((Kinds.Thickness, "Padding", "Setter"), (padding.Kind, padding.Occurrences[0].Property, padding.Occurrences[0].Element));
    }

    [Fact]
    public void FilesThatAreNotWellFormedAreSkippedAndSaidSo()
    {
        var broken = Xaml("App", "Broken.xaml", $"<Window {Ns}><Border Margin=\"8\"><Border Margin=\"8\"><Border Margin=\"8\"><Border Margin=\"8\"></Window>");
        var result = XamlRepeatedValues.Find(new([Exe()], [broken, Window(Repeat("<Border Margin=\"4\"/>", 4))], XamlCleanupSources.Read([], default), []), 4, 300, default);
        var group = Assert.Single(result.Groups);
        Assert.Equal("4,4,4,4", group.Value);
        Assert.Contains(result.Limits, limit => limit.Contains("not well-formed", StringComparison.Ordinal));
    }

    [Fact]
    public void ASearchStopsWhenCancelled()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            XamlRepeatedValues.Find(new([Exe()], [Window(Repeat("<Border Margin=\"4\"/>", 4))], XamlCleanupSources.Read([], default), []), 4, 300, cancelled.Token));
    }

    [Fact]
    public void AScopeLimitsWherePlacesAreReportedButNotWhereResourcesAreFound()
    {
        var files = new[] { Window(Repeat("<Border Margin=\"4\"/>", 4)), Window(Repeat("<Border Margin=\"4\"/>", 4), "Other.xaml", "Lib") };
        var all = Find([Exe("App", "Lib"), Library("Lib")], files);
        Assert.Equal(8, Assert.Single(all).Occurrences.Count);
        var scoped = XamlRepeatedValues.Find(new([Exe("App", "Lib"), Library("Lib")], files, XamlCleanupSources.Read([], default), [], ProjectPath("Lib")), 4, 300, default).Groups;
        Assert.All(Assert.Single(scoped).Occurrences, occurrence => Assert.EndsWith("Other.xaml", occurrence.Path));
    }

    // ------------------------------------------------------------------ Existing resources

    [Fact]
    public void AValueEqualToAResourceMergedIntoAppXamlNamesIt()
    {
        var groups = Find(
            Application(MergeColors),
            Dictionary("App", "Themes/Colors.xaml", "<SolidColorBrush x:Key=\"PanelBackground\" Color=\"#FF2D2D30\"/>"),
            Window("<Border Background=\"#2D2D30\"/><Grid Background=\"#2d2d30\"/>"));
        var group = Assert.Single(groups);
        Assert.Equal("PanelBackground", group.ResourceKey);
        Assert.EndsWith("Colors.xaml", group.ResourcePath);
        Assert.Equal(2, group.ResourceLine);
        var existing = group.Targets[0];
        Assert.Equal(("PanelBackground", false), (existing.ExistingKey, existing.Dynamic));
        Assert.Empty(existing.Excluded);
        Assert.Contains(group.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal));
        Assert.Contains(group.Targets, target => target.Id.StartsWith("file:", StringComparison.Ordinal) && target.Label == "Themes/Colors.xaml");
    }

    [Fact]
    public void AResourceInTheFileItselfCountsOnlyAfterItIsDeclaredAndAShadowingKeyHidesIt()
    {
        var groups = Find(
            Application("<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/><Thickness x:Key=\"Gap\">8</Thickness>"),
            Window("<Border Background=\"Red\"/><Border Background=\"#F00\"/><Border Margin=\"8\"/><Border Margin=\"8\"/>", resources: "<SolidColorBrush x:Key=\"Accent\" Color=\"Blue\"/>"));
        // Here Accent is the window's blue, so red matches no resource, and two places are too few without one.
        Assert.DoesNotContain(groups, group => group.Kind == Kinds.Color);
        var gap = Assert.Single(groups, group => group.Kind == Kinds.Thickness);
        Assert.Equal("Gap", gap.ResourceKey);

        var shadowed = Find(Application("<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Window("<Border Background=\"Red\"/><StackPanel><StackPanel.Resources><SolidColorBrush x:Key=\"Accent\" Color=\"Blue\"/></StackPanel.Resources><Border Background=\"Red\"/></StackPanel>"));
        var exclusion = Assert.Single(Assert.Single(shadowed).Targets[0].Excluded);
        Assert.Equal(1, exclusion.Occurrence);
        Assert.Contains("another value", exclusion.Reason);
    }

    [Fact]
    public void PlacesThatCannotReachTheResourceOrTakeItsTypeAreExcludedWithTheReason()
    {
        var groups = Find([Exe("App", "Lib"), Library("Lib"), Library("Loose")],
        [
            Application(MergeColors),
            Dictionary("App", "Themes/Colors.xaml", "<SolidColorBrush x:Key=\"PanelBackground\" Color=\"#FF2D2D30\"/>"),
            Window("<Border Background=\"#2D2D30\"/><Rectangle Fill=\"#2D2D30\"/><Border><Border.Background><SolidColorBrush Color=\"#2D2D30\"/></Border.Background></Border>"),
            Window("<Border Background=\"#2D2D30\"/>", "Unused.xaml", "Loose"),
        ]);
        var group = Assert.Single(groups);
        var existing = group.Targets[0];
        Assert.Equal("PanelBackground", existing.ExistingKey);
        var reasons = existing.Excluded.ToDictionary(exclusion => Path.GetFileName(group.Occurrences[exclusion.Occurrence].Path) + ":" + group.Occurrences[exclusion.Occurrence].Property,
            exclusion => exclusion.Reason);
        Assert.Contains("takes a Color, and 'PanelBackground' is a brush", reasons["MainWindow.xaml:Color"]);
        Assert.Contains("cannot reach", reasons["Unused.xaml:Background"]);
        Assert.Equal(2, reasons.Count);
        var app = Assert.Single(group.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal));
        Assert.Contains("does not belong to the application", Assert.Single(app.Excluded).Reason);
    }

    [Fact]
    public void AResourceUsedAsADynamicResourceElsewhereStaysDynamic()
    {
        var group = Assert.Single(Find(Application("<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"),
            Window("<Border Background=\"Red\"/><Border Background=\"Red\"/><Border BorderBrush=\"{DynamicResource Accent}\"/>")));
        Assert.True(group.Targets[0].Dynamic);
    }

    [Fact]
    public void ANewKeyAvoidsTheKeysOfEveryTargetDictionary()
    {
        var group = Assert.Single(Find(Application("<SolidColorBrush x:Key=\"Margin8\" Color=\"Red\"/>"), Window(Repeat("<Border Margin=\"8\"/>", 4))));
        Assert.Equal("Margin82", group.SuggestedKey);
    }

    // ------------------------------------------------------------------ Edits

    [Fact]
    public void UsingAnExistingResourceReplacesEachChosenLiteral()
    {
        var window = Window("<Border Background=\"#2D2D30\"/>\n<Grid Background=\"#2d2d30\"/>");
        var files = new[] { Application(MergeColors), Dictionary("App", "Themes/Colors.xaml", "<SolidColorBrush x:Key=\"PanelBackground\" Color=\"#FF2D2D30\"/>"), window };
        var group = Assert.Single(Find(files));
        var result = Edit(group, group.Targets[0].Id, null, files, [1]);
        Assert.Equal(window.Text!.Replace("<Grid Background=\"#2d2d30\"/>", "<Grid Background=\"{StaticResource PanelBackground}\"/>", StringComparison.Ordinal), After(result, window));
        Assert.Single(result.Edit!.Documents);
        var dynamic = Edit(group, group.Targets[0].Id, null, files, dynamic: true);
        Assert.Contains("{DynamicResource PanelBackground}", After(dynamic, window));
    }

    [Fact]
    public void ANewBrushGoesToAppXamlAndEveryPlaceRefersToIt()
    {
        var app = Application("");
        var first = Window(Repeat("<Border Background=\"#2D2D30\"/>", 2));
        var second = Window(Repeat("<Border Background=\"#2D2D30\"/>", 2), "Second.xaml");
        var files = new[] { app, first, second };
        var group = Assert.Single(Find(files));
        var target = Assert.Single(group.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal));
        var result = Edit(group, target.Id, group.SuggestedKey, files);
        Assert.Equal(3, result.Edit!.Documents.Count);
        Assert.Contains("<Application.Resources>\n    <SolidColorBrush x:Key=\"Background2D2D30Brush\" Color=\"#2D2D30\" />\n</Application.Resources>", After(result, app));
        Assert.Equal(2, CountOf(After(result, second), "Background=\"{StaticResource Background2D2D30Brush}\""));
        Assert.DoesNotContain("#2D2D30", After(result, first));
    }

    [Fact]
    public void EachKindIsWrittenAsItsOwnElementAndTheSystemNamespaceIsAddedOnce()
    {
        var window = Window(Repeat("<TextBlock FontSize=\"13\" Margin=\"4,2\"/>", 2) + Repeat("<Border CornerRadius=\"3\" Width=\"120\"/>", 2)
            + Repeat("<TextBlock FontFamily=\"Segoe UI\"/>", 2) + Repeat("<DoubleAnimation Duration=\"0:0:0.2\"/>", 2) + Repeat("<GradientStop Color=\"#336699\"/>", 2),
            resources: "<SolidColorBrush x:Key=\"Unrelated\" Color=\"Red\"/>");
        var files = new[] { window };
        var groups = Find([Exe()], files, minimum: 2);
        string Own(string kind)
        {
            var group = Assert.Single(groups, group => group.Kind == kind);
            return After(Edit(group, "own", group.SuggestedKey, files), window);
        }
        var fontSize = Own(Kinds.FontSize);
        Assert.Contains("<sys:Double x:Key=\"FontSize13\">13</sys:Double>", fontSize);
        Assert.Equal(1, CountOf(fontSize, "xmlns:sys=\"clr-namespace:System;assembly=mscorlib\""));
        Assert.Equal(2, CountOf(fontSize, "FontSize=\"{StaticResource FontSize13}\""));
        Assert.Contains("<sys:Double x:Key=\"Width120\">120</sys:Double>", Own(Kinds.Size));
        Assert.Contains("<Thickness x:Key=\"Margin4_2\">4,2</Thickness>", Own(Kinds.Thickness));
        Assert.Contains("<CornerRadius x:Key=\"CornerRadius3\">3</CornerRadius>", Own(Kinds.CornerRadius));
        Assert.Contains("<FontFamily x:Key=\"SegoeUIFont\">Segoe UI</FontFamily>", Own(Kinds.FontFamily));
        var duration = Own(Kinds.Duration);
        Assert.Contains("<Duration x:Key=\"Duration200ms\">0:0:0.2</Duration>", duration);
        Assert.Equal(2, CountOf(duration, "Duration=\"{StaticResource Duration200ms}\""));
        var color = Own(Kinds.Color);
        Assert.Contains("<Color x:Key=\"Color336699Color\">#336699</Color>", color);
        // The entry follows the dictionary's existing one.
        Assert.True(color.IndexOf("x:Key=\"Unrelated\"", StringComparison.Ordinal) < color.IndexOf("x:Key=\"Color336699Color\"", StringComparison.Ordinal));
    }

    [Fact]
    public void EachFileCanGetItsOwnResourceAndAKeyTakenThereIsRefused()
    {
        var first = Window(Repeat("<Border Margin=\"8\"/>", 2));
        var second = Window(Repeat("<Border Margin=\"8\"/>", 2), "Second.xaml", resources: "<Thickness x:Key=\"Taken\">1</Thickness>");
        var files = new[] { first, second };
        var group = Assert.Single(Find(files));
        var own = Assert.Single(group.Targets, target => target.Id == "own");
        Assert.Contains("Taken", own.Keys);
        var result = Edit(group, "own", "Gap", files);
        Assert.Contains("<Window.Resources>", After(result, first));
        Assert.Contains("<Thickness x:Key=\"Taken\">1</Thickness>\n    <Thickness x:Key=\"Gap\">8</Thickness></Window.Resources>", After(result, second));
        Assert.Contains("already has", Edit(group, "own", "Taken", files).Error);
        Assert.Contains("starts with a letter", Edit(group, "own", "1x", files).Error);
    }

    [Fact]
    public void ABrushCannotServeAColorPropertySoThoseStayAndTheReviewSaysSo()
    {
        var window = Window(Repeat("<Border Background=\"#2D2D30\"/>", 2) + Repeat("<GradientStop Color=\"#2D2D30\"/>", 2));
        var files = new[] { Application(""), window };
        var group = Assert.Single(Find(files));
        var result = Edit(group, Assert.Single(group.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal)).Id, "Panel", files);
        var after = After(result, window);
        Assert.Equal(2, CountOf(after, "Color=\"#2D2D30\""));
        Assert.Contains(result.Edit!.Warnings, warning => warning.Contains("cannot take a brush", StringComparison.Ordinal));
    }

    [Fact]
    public void AFileChangedSinceTheSearchRefusesTheEdit()
    {
        var window = Window(Repeat("<Border Margin=\"8\"/>", 4));
        var group = Assert.Single(Find(window));
        var changed = window with { Text = window.Text!.Replace("<StackPanel>", "<StackPanel Tag=\"x\">", StringComparison.Ordinal) };
        Assert.Contains("changed since the search", Edit(group, "own", "Gap", [changed]).Error);
        Assert.Contains("Tick at least one", Edit(group, "own", "Gap", [window], []).Error);
    }

    [Fact]
    public void UsesBeforeTheResourcesOfTheirFileBecomeDynamic()
    {
        var text = $"<Window {Ns} Background=\"#123456\">\n<StackPanel Background=\"#123456\"/>\n</Window>";
        var window = Xaml("App", "MainWindow.xaml", text);
        var group = Assert.Single(Find([Exe()], [window], minimum: 2));
        var result = Edit(group, "own", "Ink", [window]);
        var after = After(result, window);
        Assert.Contains("Background=\"{DynamicResource Ink}\">", after);
        Assert.Contains("<StackPanel Background=\"{StaticResource Ink}\"/>", after);
        Assert.Contains(result.Edit!.Warnings, warning => warning.Contains("DynamicResource", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ A new key that a nearer dictionary already has

    /// <summary>Two Margin="8" inside a panel whose resources hold Margin8 = 2, and two outside it.</summary>
    private static XamlCleanupFile ShadowedWindow(string key = "Margin8") => Window(
        $"<StackPanel><StackPanel.Resources><Thickness x:Key=\"{key}\">2</Thickness></StackPanel.Resources>\n{Repeat("<Border Margin=\"8\"/>", 2)}\n</StackPanel>\n{Repeat("<TextBlock Margin=\"8\"/>", 2)}");

    [Fact]
    public void ANewResourceIsNotUsedWhereANearerDictionaryHasItsKey()
    {
        var window = ShadowedWindow();
        var files = new[] { Application(""), window };
        var group = Assert.Single(Find(files));
        var app = Assert.Single(group.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal));
        var result = Edit(group, app.Id, "Margin8", files);
        var after = After(result, window);
        Assert.Equal(2, CountOf(after, "<Border Margin=\"8\"/>"));
        Assert.Equal(2, CountOf(after, "<TextBlock Margin=\"{StaticResource Margin8}\"/>"));
        Assert.Contains(result.Edit!.Warnings, warning => warning.Contains("Margin8", StringComparison.Ordinal) && warning.Contains("StackPanel", StringComparison.Ordinal));
        Assert.Contains("Choose another key", Edit(group, app.Id, "Margin8", files, [0, 1]).Error);
        // Each file's own resources sit above the panel too.
        Assert.Equal(2, CountOf(After(Edit(group, "own", "Margin8", files), window), "<Border Margin=\"8\"/>"));
        // The suggested key is one no place sees elsewhere.
        Assert.Equal("Margin82", group.SuggestedKey);
    }

    private static int[] Shadowed(XamlRepeatedValueTarget target, string key) => [.. target.ShadowedBy(key).Select(exclusion => exclusion.Occurrence).Distinct().Order()];

    [Fact]
    public void ResourcesOfAStyleATemplateAndTheFileRootAreSearchedBeforeTheApplication()
    {
        var resources = "<Thickness x:Key=\"RootGap\">2</Thickness><Style x:Key=\"Framed\" TargetType=\"Border\"><Style.Resources><Thickness x:Key=\"StyleGap\">2</Thickness></Style.Resources>"
            + "<Setter Property=\"Margin\" Value=\"8\"/></Style>";
        var template = "<ItemsControl><ItemsControl.ItemTemplate><DataTemplate><DataTemplate.Resources><Thickness x:Key=\"TemplateGap\">2</Thickness></DataTemplate.Resources>"
            + "<Border Margin=\"8\"/></DataTemplate></ItemsControl.ItemTemplate></ItemsControl>";
        var window = Window(template + "\n" + Repeat("<Border Margin=\"8\"/>", 2), resources: resources);
        var files = new[] { Application(""), window };
        var group = Assert.Single(Find(files));
        Assert.Equal(["Setter", "Border", "Border", "Border"], group.Occurrences.Select(occurrence => occurrence.Element));
        var app = Assert.Single(group.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal));
        Assert.Equal([0], Shadowed(app, "StyleGap"));
        Assert.Equal([1], Shadowed(app, "TemplateGap"));
        Assert.Equal([0, 1, 2, 3], Shadowed(app, "RootGap"));
        Assert.Empty(Shadowed(app, "Elsewhere"));
        Assert.Contains("the DataTemplate resources in MainWindow.xaml", Assert.Single(app.ShadowedBy("TemplateGap")).Reason);
        // The file root's own resources are the "own" target itself: a key there is taken, not shadowed.
        var own = Assert.Single(group.Targets, target => target.Id == "own");
        Assert.Contains("RootGap", own.Keys);
        Assert.Empty(Shadowed(own, "RootGap"));
        Assert.Equal([1], Shadowed(own, "TemplateGap"));
        var after = After(Edit(group, app.Id, "TemplateGap", files), window);
        Assert.Contains("<DataTemplate.Resources><Thickness x:Key=\"TemplateGap\">2</Thickness></DataTemplate.Resources><Border Margin=\"8\"/>", after);
        Assert.Equal(2, CountOf(after, "<Border Margin=\"{StaticResource TemplateGap}\"/>"));
        Assert.Contains("<Setter Property=\"Margin\" Value=\"{StaticResource TemplateGap}\"/>", after);
        Assert.DoesNotContain("Gap", group.SuggestedKey);
    }

    [Fact]
    public void AMergedDictionaryIsShadowedByItsOwnersEntriesAndByThoseMergedAfterIt()
    {
        var app = Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Themes/Early.xaml\"/>"
            + "<ResourceDictionary Source=\"Themes/Sizes.xaml\"/><ResourceDictionary Source=\"Themes/Late.xaml\"/></ResourceDictionary.MergedDictionaries>"
            + "<Thickness x:Key=\"AppGap\">2</Thickness></ResourceDictionary>");
        var window = Window(Repeat("<Border Margin=\"8\"/>", 4), resources: "<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Themes/Local.xaml\"/>"
            + "</ResourceDictionary.MergedDictionaries><Thickness x:Key=\"RootGap\">2</Thickness></ResourceDictionary>");
        var files = new[]
        {
            app, window, Dictionary("App", "Themes/Early.xaml", "<Thickness x:Key=\"EarlyGap\">2</Thickness>"), Dictionary("App", "Themes/Sizes.xaml", "<Thickness x:Key=\"SizesGap\">3</Thickness>"),
            Dictionary("App", "Themes/Late.xaml", "<Thickness x:Key=\"LateGap\">2</Thickness>"), Dictionary("App", "Themes/Local.xaml", "<Thickness x:Key=\"LocalGap\">2</Thickness>"),
        };
        var group = Assert.Single(Find(files));
        int[] all = [0, 1, 2, 3];
        var sizes = Assert.Single(group.Targets, target => target.Id.EndsWith("Sizes.xaml", StringComparison.Ordinal));
        Assert.Contains("SizesGap", sizes.Keys);
        Assert.Equal(all, Shadowed(sizes, "AppGap"));
        Assert.Equal(all, Shadowed(sizes, "LateGap"));
        Assert.Equal(all, Shadowed(sizes, "RootGap"));
        Assert.Equal(all, Shadowed(sizes, "LocalGap"));
        Assert.Empty(Shadowed(sizes, "EarlyGap"));
        var application = Assert.Single(group.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal));
        Assert.Empty(Shadowed(application, "LateGap"));
        Assert.Empty(Shadowed(application, "EarlyGap"));
        Assert.Equal(all, Shadowed(application, "LocalGap"));
        var local = Assert.Single(group.Targets, target => target.Id.EndsWith("Local.xaml", StringComparison.Ordinal));
        Assert.Equal(all, Shadowed(local, "RootGap"));
        Assert.Empty(Shadowed(local, "AppGap"));
        Assert.Contains("Choose another key", Edit(group, sizes.Id, "LateGap", files).Error);
    }

    [Fact]
    public void ANewStyleKeyIsShadowedLikeAValueButAnImplicitStyleIsNot()
    {
        var button = "<Button Background=\"Red\" Foreground=\"White\" Padding=\"8\"/>";
        var window = Window($"<StackPanel><StackPanel.Resources><SolidColorBrush x:Key=\"ActionButton\" Color=\"Red\"/></StackPanel.Resources>\n{Repeat(button, 2)}\n</StackPanel>\n"
            + $"<StackPanel><StackPanel.Resources><Style TargetType=\"Button\"/></StackPanel.Resources>\n{button}\n</StackPanel>\n{Repeat(button, 2)}");
        var files = new[] { Application(""), window };
        var style = Assert.Single(Find([Exe()], files, minimum: 10), group => group.Kind == Kinds.Style);
        Assert.Equal(5, style.Occurrences.Count);
        var app = Assert.Single(style.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal));
        Assert.Equal([0, 1], Shadowed(app, "ActionButton"));
        // The implicit style's dictionary has no key a new style could take; the element it styles is left out for that reason alone.
        Assert.DoesNotContain(app.Shadows!, shadow => shadow.Occurrences.Contains(2));
        Assert.Contains("implicit Button style", style.Occurrences[2].Excluded);
        Assert.NotEqual("ActionButton", style.SuggestedKey);
        var result = Edit(style, app.Id, "ActionButton", files);
        var after = After(result, window);
        Assert.Equal(2, CountOf(after, "<Button Style=\"{StaticResource ActionButton}\"/>"));
        Assert.Equal(3, CountOf(after, button));
        Assert.Contains(result.Edit!.Warnings, warning => warning.Contains("already means", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyTheResourceAStaticResourceFindsFirstHoldsAValue()
    {
        var app = Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Red.xaml\"/><ResourceDictionary Source=\"Blue.xaml\"/>"
            + "</ResourceDictionary.MergedDictionaries></ResourceDictionary>");
        var files = new[]
        {
            app, Dictionary("App", "Red.xaml", "<SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/>"), Dictionary("App", "Blue.xaml", "<SolidColorBrush x:Key=\"Accent\" Color=\"Blue\"/>"),
            Window(Repeat("<Border Background=\"Red\"/>", 2) + "\n" + Repeat("<Border Background=\"Blue\"/>", 2)),
        };
        var group = Assert.Single(Find(files));
        Assert.Equal(("#FF0000FF", "Accent"), (group.Value, group.ResourceKey));
        Assert.EndsWith("Blue.xaml", group.ResourcePath);
        Assert.Single(group.Targets, target => target.ExistingKey == "Accent");
    }

    // ------------------------------------------------------------------ Style candidates

    [Fact]
    public void ElementsThatShareThreeAttributesBecomeAStyleCandidate()
    {
        var window = Window(Repeat("<Button Background=\"Red\" Foreground=\"White\" Padding=\"8\" Content=\"A\"/>", 3) + "<Button Background=\"Red\" Foreground=\"White\" Content=\"B\"/>");
        var files = new[] { Application(""), window };
        var groups = Find([Exe()], files, minimum: 10);
        var style = Assert.Single(groups, group => group.Kind == Kinds.Style);
        Assert.Equal("Button", style.TargetType);
        Assert.Equal(["Background=Red", "Foreground=White", "Padding=8"], style.Properties);
        Assert.Equal(3, style.Occurrences.Count);
        Assert.Equal("ButtonStyle", style.SuggestedKey);

        var result = Edit(style, Assert.Single(style.Targets, target => target.Id.StartsWith("app:", StringComparison.Ordinal)).Id, "ActionButton", files);
        Assert.Contains("    <Style x:Key=\"ActionButton\" TargetType=\"Button\">\n        <Setter Property=\"Background\" Value=\"Red\" />\n        <Setter Property=\"Foreground\" Value=\"White\" />\n        <Setter Property=\"Padding\" Value=\"8\" />\n    </Style>\n</Application.Resources>",
            After(result, files[0]).Replace("\r\n", "\n", StringComparison.Ordinal));
        var after = After(result, window);
        Assert.Equal(3, CountOf(after, "<Button Style=\"{StaticResource ActionButton}\" Content=\"A\"/>"));
        Assert.Contains("<Button Background=\"Red\" Foreground=\"White\" Content=\"B\"/>", after);
    }

    [Fact]
    public void AnElementThatTakesAnImplicitStyleIsExcludedFromAStyleCandidate()
    {
        var files = new[] { Application("<Style TargetType=\"Button\"/>"), Window(Repeat("<Button Background=\"Red\" Foreground=\"White\" Padding=\"8\"/>", 3)) };
        var style = Assert.Single(Find([Exe()], files, minimum: 10), group => group.Kind == Kinds.Style);
        Assert.All(style.Occurrences, occurrence => Assert.Contains("implicit Button style", occurrence.Excluded));
        Assert.Contains("Tick at least one", Edit(style, style.Targets[0].Id, "S", files).Error);
    }

    // ------------------------------------------------------------------ At the caret

    [Fact]
    public void TheCaretOnALiteralThatEqualsAResourceInReachOffersIt()
    {
        var app = Application(MergeColors);
        var colors = "<ResourceDictionary " + Ns + "><SolidColorBrush x:Key=\"PanelBackground\" Color=\"#FF2D2D30\"/><Color x:Key=\"PanelColor\">#2D2D30</Color></ResourceDictionary>";
        var text = $"<Window {Ns}><Window.Resources><Thickness x:Key=\"Gap\">8</Thickness></Window.Resources><StackPanel><Border Background=\"#2d2d30\" Margin=\"8,8\" Padding=\"8\"/></StackPanel></Window>";
        IReadOnlyList<XamlResourceFile> files =
        [
            new("/work/App/App.xaml", app.Text!, 0, "App.xaml", true),
            new("/work/App/Themes/Colors.xaml", colors, 0, "Themes/Colors.xaml (merged into the application)", false),
        ];
        XamlRefactoringInput At(string marker) => new("/work/App/MainWindow.xaml", text, 1, text.IndexOf(marker, StringComparison.Ordinal) + marker.Length - 1, Files: files);
        var background = XamlRefactorings.UseResourceOffers(At("#2d2d30\""));
        var use = Assert.Single(background);
        Assert.Equal(("Use resource 'PanelBackground'", Kinds.Color, "#FF2D2D30"), (use.Offer.Title, use.Kind, use.Value));
        Assert.Equal("Gap", Assert.Single(XamlRefactorings.UseResourceOffers(At("Margin=\"8,8\""))).Key);
        var applied = XamlRefactorings.ApplyUseResource(At("Margin=\"8,8\""), XamlRepeatedValueKinds.UseResourcePrefix + "Gap");
        Assert.Contains("Margin=\"{StaticResource Gap}\" Padding=\"8\"", XamlRefactorings.ApplyEdits(text, applied.Edit!.Documents.Single().Edits));
        Assert.NotNull(XamlRefactorings.ApplyUseResource(At("Margin=\"8,8\""), XamlRepeatedValueKinds.UseResourcePrefix + "Other").Error);
        // A resource declared after the use is not found by a StaticResource there.
        var later = $"<Window {Ns}><StackPanel><Border Margin=\"8\"/><StackPanel.Resources><Thickness x:Key=\"Late\">8</Thickness></StackPanel.Resources></StackPanel></Window>";
        Assert.Empty(XamlRefactorings.UseResourceOffers(new("/work/App/Late.xaml", later, 1, later.IndexOf("\"8\"", StringComparison.Ordinal) + 1)));
    }

    [Fact]
    public void TheLastDictionaryMergedIntoTheApplicationDecidesWhatAKeyMeansAtTheCaret()
    {
        var red = "<ResourceDictionary " + Ns + "><SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/></ResourceDictionary>";
        var blue = "<ResourceDictionary " + Ns + "><SolidColorBrush x:Key=\"Accent\" Color=\"Blue\"/></ResourceDictionary>";
        var app = Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Red.xaml\"/><ResourceDictionary Source=\"Blue.xaml\"/></ResourceDictionary.MergedDictionaries></ResourceDictionary>");
        var text = $"<Window {Ns}><StackPanel><Border Background=\"Red\" BorderBrush=\"Blue\"/></StackPanel></Window>";
        IReadOnlyList<XamlResourceFile> files =
        [
            new("/work/App/App.xaml", app.Text!, 0, "App.xaml", true),
            new("/work/App/Red.xaml", red, 0, "Red.xaml (merged into the application)", false),
            new("/work/App/Blue.xaml", blue, 0, "Blue.xaml (merged into the application)", false),
        ];
        XamlRefactoringInput At(string marker) => new("/work/App/MainWindow.xaml", text, 1, text.IndexOf(marker, StringComparison.Ordinal) + marker.Length - 1, Files: files);
        Assert.Empty(XamlRefactorings.UseResourceOffers(At("Background=\"Red\"")));
        Assert.NotNull(XamlRefactorings.ApplyUseResource(At("Background=\"Red\""), XamlRepeatedValueKinds.UseResourcePrefix + "Accent").Error);
        Assert.Equal("Accent", Assert.Single(XamlRefactorings.UseResourceOffers(At("BorderBrush=\"Blue\""))).Key);
    }

    [Fact]
    public void InOneDictionaryItsOwnEntriesComeFirstThenItsMergedOnesFromTheLast()
    {
        var blue = "<ResourceDictionary " + Ns + "><SolidColorBrush x:Key=\"Accent\" Color=\"Blue\"/></ResourceDictionary>";
        var app = Application("<ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"Blue.xaml\"/>"
            + "<ResourceDictionary><SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/></ResourceDictionary></ResourceDictionary.MergedDictionaries></ResourceDictionary>");
        var resources = "<Window.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary><SolidColorBrush x:Key=\"Ink\" Color=\"Green\"/>"
            + "</ResourceDictionary></ResourceDictionary.MergedDictionaries><SolidColorBrush x:Key=\"Ink\" Color=\"Black\"/></ResourceDictionary></Window.Resources>";
        var text = $"<Window {Ns}>{resources}<StackPanel><Border Background=\"Red\" BorderBrush=\"Blue\" Tag=\"x\"/><TextBlock Foreground=\"Green\" Background=\"Black\"/></StackPanel></Window>";
        IReadOnlyList<XamlResourceFile> files =
        [
            new("/work/App/App.xaml", app.Text!, 0, "App.xaml", true),
            new("/work/App/Blue.xaml", blue, 0, "Blue.xaml (merged into the application)", false, SourceAt: app.Text!.IndexOf("<ResourceDictionary Source", StringComparison.Ordinal)),
        ];
        XamlRefactoringInput At(string marker) => new("/work/App/MainWindow.xaml", text, 1, text.IndexOf(marker, StringComparison.Ordinal) + marker.Length - 1, Files: files);
        Assert.Equal("Accent", Assert.Single(XamlRefactorings.UseResourceOffers(At("Background=\"Red\""))).Key);
        Assert.Empty(XamlRefactorings.UseResourceOffers(At("BorderBrush=\"Blue\"")));
        Assert.Equal("Ink", Assert.Single(XamlRefactorings.UseResourceOffers(At("Background=\"Black\""))).Key);
        Assert.Empty(XamlRefactorings.UseResourceOffers(At("Foreground=\"Green\"")));
    }

    [Fact]
    public void EverywhereIsWrittenAndReadBack()
    {
        var kind = XamlRepeatedValueKinds.Everywhere(Kinds.Color, "#FF2D2D30", "PanelBackground");
        Assert.Equal((Kinds.Color, "#FF2D2D30", "PanelBackground"), XamlRepeatedValueKinds.ParseEverywhere(kind));
        Assert.Null(XamlRepeatedValueKinds.ParseEverywhere(XamlRepeatedValueKinds.UseResourcePrefix + "PanelBackground"));
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (int index = text.IndexOf(part, StringComparison.Ordinal); index >= 0; index = text.IndexOf(part, index + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }
}
