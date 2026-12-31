using System.IO;
using System.Security.Cryptography;
using System.Text;
using WpfStudio.Contracts;
using WpfStudio.PreviewHost;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>
/// Live preview keeps its view when an edit only changes how the text is laid out. Everything that points into the text has to follow,
/// and an edit that could change the view has to render it again.
/// </summary>
[Collection("WPF preview")]
public sealed class PreviewReuseTests(PreviewFixture fixture) : IDisposable
{
    private const string Namespaces = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:d='http://schemas.microsoft.com/expression/blend/2008' xmlns:mc='http://schemas.openxmlformats.org/markup-compatibility/2006' mc:Ignorable='d'";
    private const string FixtureNamespace = "xmlns:c='clr-namespace:WpfStudio.PreviewFixture'";
    private static readonly string AssemblyPath = Path.Combine(AppContext.BaseDirectory, "CompiledFixture", "WpfStudio.PreviewFixture.dll");

    private const string View = $$"""
        <Grid {{Namespaces}} x:Name='Root'>
          <Canvas x:Name='Panel'>
            <Button x:Name='Subject' Canvas.Left='20' Canvas.Top='10' Width='80' Height='40' Content='Save'/>
            <TextBlock x:Name='Broken' Text='{Binding Missing}'>
            </TextBlock>
          </Canvas>
        </Grid>
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("WpfStudio.PreviewReuse.").FullName;
    private long _version = 5000;
    private PreviewEngine Engine => fixture.Engine;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private PreviewRequest Request(string text) => new("C:/preview/Reuse.xaml", text, ++_version, 400, 300, ReuseUnchanged: true);

    private async Task<PreviewSnapshot> Render(PreviewRequest request)
    {
        var snapshot = await Engine.RenderAsync(request, default);
        Assert.True(snapshot.Success, Messages(snapshot));
        Assert.Equal(request.Version, snapshot.Version);
        return snapshot;
    }

    private Task<PreviewSnapshot> Render(string text) => Render(Request(text));
    private static string Messages(PreviewSnapshot snapshot) => string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message));

    /// <summary>A render makes new elements, and every element gets an id of its own.</summary>
    private static bool IsSameView(PreviewSnapshot one, PreviewSnapshot other) => one.Nodes.Select(node => node.Id).SequenceEqual(other.Nodes.Select(node => node.Id));

    /// <summary>Everything the host tells about the view that is a position in the text, in the order of the outline and without ids.</summary>
    private static async Task<string> Describe(PreviewClient client, PreviewSnapshot snapshot)
    {
        var text = new StringBuilder();
        foreach (var node in snapshot.Nodes) text.AppendLine($"{node.Type} {node.Name} {node.Bounds} {node.Source}");
        foreach (var diagnostic in snapshot.Diagnostics.Where(diagnostic => diagnostic.Line is not null).OrderBy(diagnostic => diagnostic.Line).ThenBy(diagnostic => diagnostic.Column))
            text.AppendLine($"{diagnostic.Severity} {diagnostic.Line}:{diagnostic.Column} {diagnostic.Property}");
        foreach (var data in snapshot.DesignData ?? []) text.AppendLine($"{data.Property} {data.Kind} {data.Line}:{data.Column}");
        foreach (var node in snapshot.Nodes.Where(node => node.Name is not null))
        {
            var inspection = await client.InspectAsync(new(snapshot.Version, node.Id));
            text.AppendLine($"{node.Name}: {inspection.Node!.Source}");
            if (inspection.LayoutEditing is { } layout) text.AppendLine($"  layout {layout.Available} {layout.Element} {layout.Parent} {layout.SourceHash}");
            foreach (var property in inspection.Properties)
            {
                foreach (var declaration in property.BindingSources?.Declarations ?? [])
                    text.AppendLine($"  {property.Name} {declaration.Kind} {declaration.Path} {declaration.Status} {declaration.Source}");
            }
            foreach (var property in inspection.Properties.Where(property => property.Name is "Background" or "Text" or "Foreground"))
            {
                var appearance = (await client.GetAppearanceAsync(new(snapshot.Version, node.Id, property.Name, property.OwnerType, property.OwnerAssembly))).Snapshot;
                foreach (var declaration in appearance.Declarations) text.AppendLine($"  {property.Name} {declaration.Kind} {declaration.Property} {declaration.Source}");
                foreach (var resource in appearance.ResourceEvents) text.AppendLine($"  {property.Name} {resource.Key} {resource.Source}");
            }
        }
        return text.ToString();
    }

    [Fact]
    public async Task AfterEditsThatOnlyMoveTextEveryPositionIsWhatAFullRenderReports()
    {
        string source = $$"""
            <Grid {{Namespaces}} {{FixtureNamespace}} x:Name='Root' DataContext='{x:Static c:BindingSourceData.Instance}' d:DesignWidth='300'>
              <Grid.Resources>
                <SolidColorBrush x:Key='Accent' Color='Red'/>
                <Style x:Key='Shared' TargetType='TextBlock'><Setter Property='Text' Value='{Binding Primary}'/></Style>
                <ControlTemplate x:Key='Template' TargetType='Button'><Border x:Name='Chrome' Background='{StaticResource Accent}'><ContentPresenter/></Border></ControlTemplate>
              </Grid.Resources>
              <Canvas x:Name='Panel'>
                <Button x:Name='Templated' Template='{StaticResource Template}' Canvas.Left='5' Width='60' Height='20'>Go</Button>
                <TextBlock x:Name='Inline' Text='{Binding Primary}' Foreground='{StaticResource Accent}'/>
                <TextBlock x:Name='Styled' Style='{StaticResource Shared}'/>
                <TextBlock x:Name='Multi'><TextBlock.Text><MultiBinding StringFormat='{}{0} {1}'><Binding Path='Primary'/><Binding Path='Secondary'/></MultiBinding></TextBlock.Text></TextBlock>
                <TextBlock x:Name='Broken' Text='{Binding Missing}'/>
              </Canvas>
            </Grid>
            """.ReplaceLineEndings("\n");
        // Each edit is made to the text of the one before, as someone types.
        (string Name, Func<string, string> Edit)[] edits =
        [
            ("a line break above everything", text => "\n" + text),
            ("a comment", text => text.Replace("  <Canvas", "  <!-- The panel. -->\n  <Canvas")),
            ("another indentation", text => text.Replace("    <TextBlock x:Name='Inline'", "\t\t\t<TextBlock x:Name='Inline'")),
            ("attributes on their own lines", text => text.Replace(" Text='{Binding Primary}' Foreground", "\n        Text='{Binding Primary}'\n        Foreground")),
            ("double quotes", text => text.Replace("Path='Primary'", "Path=\"Primary\"")),
            ("a space before the end of a tag", text => text.Replace("Value='{Binding Primary}'/>", "Value='{Binding Primary}'   />")),
            ("other line endings", text => text.ReplaceLineEndings("\r\n")),
            ("a character entity", text => text.Replace("Property='Text'", "Property='&#84;ext'"))
        ];
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        await using var full = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        PreviewRequest Next(string text) => new("C:/project/Reuse.xaml", text, ++_version, 400, 300, AssemblyPath, AppContext.BaseDirectory,
            ApplicationResourcePath: null, ReuseUnchanged: true);
        var before = await client.RenderAsync(Next(source));
        Assert.True(before.Success, Messages(before));
        string untouched = await Describe(client, before);
        Assert.Contains("Text Binding Primary", untouched);
        Assert.Contains("layout True", untouched);
        foreach (var (name, edit) in edits)
        {
            string edited = edit(source);
            Assert.NotEqual(source, edited);
            source = edited;
            var after = await client.RenderAsync(Next(source));
            Assert.True(IsSameView(before, after), name + " rendered the view again");
            Assert.Equal(before.PngBytes, after.PngBytes);
            var expected = await full.RenderAsync(Next(source) with { ReuseUnchanged = false });
            Assert.Equal(await Describe(full, expected), await Describe(client, after));
        }
    }

    [Fact]
    public async Task ASkippedEditAnswersPickingAndLayoutEditsForTheTextAsItIsNow()
    {
        var before = await Render(View);
        string edited = View.Replace("    <Button", "\n\n    <!-- Moved. -->\n      <Button");
        var after = await Render(edited);
        Assert.True(IsSameView(before, after));

        var picked = await Engine.PickAsync(new(after.Version, 30, 20, PreferAuthored: true), default);
        Assert.Equal("Subject", picked.Node!.Name);
        Assert.Equal(edited.IndexOf("<Button", StringComparison.Ordinal), picked.Node.Source!.Start);
        Assert.Equal(6, picked.Node.Source.Line);
        var layout = picked.LayoutEditing!;
        Assert.True(layout.Available, layout.Status);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(edited))), layout.SourceHash);
        Assert.Equal(edited.IndexOf("<Canvas", StringComparison.Ordinal), layout.Parent!.Start);
        var validation = await Engine.ValidateLayoutEditAsync(new(after.Version, picked.Node.Id, layout.Token!, layout.Surface, new(Width: 90)), default);
        Assert.True(validation.Success, validation.Error);

        // A capture reads the view again, and it reads the positions from the document that moved.
        var captured = await Engine.CaptureAsync(new(after.Version), default);
        Assert.Equal(after.Nodes.Select(node => node.Source), captured.Nodes.Select(node => node.Source));
    }

    public static TheoryData<string, string, string> ChangesTheViewCanShow => new()
    {
        { "a value", "Width='80'", "Width='81'" },
        { "a text", "Content='Save'", "Content='Save '" },
        { "the order of two attributes", "Width='80' Height='40'", "Height='40' Width='80'" },
        { "a new element", "<Button", "<Border/><Button" },
        { "a removed attribute", " Height='40'", "" },
        { "space where there was none", "<TextBlock x:Name='Broken' Text='{Binding Missing}'>\n    </TextBlock>", "<TextBlock x:Name='Broken' Text='{Binding Missing}'></TextBlock>" },
        { "words in an element", "<TextBlock x:Name='Broken' Text='{Binding Missing}'>\n", "<TextBlock x:Name='Broken'>One  two\n" }
    };

    [Theory, MemberData(nameof(ChangesTheViewCanShow))]
    public async Task AnEditTheViewCanShowRendersIt(string name, string from, string to)
    {
        string text = View.ReplaceLineEndings("\n");
        Assert.Contains(from, text);
        var before = await Render(text);
        Assert.False(IsSameView(before, await Render(text.Replace(from, to))), name);
    }

    [Theory]
    [InlineData("<TextBlock xml:space='preserve'>\n  </TextBlock>", "\n  ", "\n    ")]
    [InlineData("<TextBlock>One two</TextBlock>", "One two", "One  two")]
    [InlineData("<TextBlock>One two</TextBlock>", "One two", "One<!-- --> two")]
    [InlineData("<TextBlock><Run>One</Run><Run>Two</Run></TextBlock>", "</Run><Run>", "</Run> <Run>")]
    [InlineData("<Grid><Grid.Resources><XmlDataProvider x:Key='Data' XPath='/a'><x:XData><a xmlns=''>1</a></x:XData></XmlDataProvider></Grid.Resources></Grid>", "<a xmlns=''>1", "<a xmlns=''> 1")]
    public async Task SpacesAndCommentsThatAreContentRenderTheView(string content, string from, string to)
    {
        string text = $"<Grid {Namespaces}>{content}</Grid>";
        Assert.Contains(from, text);
        var before = await Render(text);
        Assert.False(IsSameView(before, await Render(text.Replace(from, to))));
    }

    [Fact]
    public async Task AnotherRequestOrAWishForARefreshRendersTheSameText()
    {
        var before = await Render(View);
        Assert.True(IsSameView(before, await Render(View)));
        Func<PreviewRequest, PreviewRequest>[] others =
        [
            request => request with { ReuseUnchanged = false },
            request => request with { Width = 420 },
            request => request with { UseDesignTimeValues = false },
            request => request with { Path = "C:/preview/Other.xaml" },
            request => request with { Sample = new(PreviewSampleState.Empty) },
            request => request with { SymbolDirectories = ["C:/symbols"] }
        ];
        foreach (var other in others)
        {
            before = await Render(View);
            Assert.False(IsSameView(before, await Render(other(Request(View)))), other(Request(View)).ToString());
        }
    }

    [Fact]
    public async Task ListsWithTheSameItemsAskForTheSameView()
    {
        PreviewRequest WithLists() => Request(View) with
        {
            References = new([], ["C:/libraries"], []),
            SymbolDirectories = ["C:/symbols"]
        };
        var before = await Render(WithLists());
        Assert.True(IsSameView(before, await Render(WithLists())));
        Assert.False(IsSameView(before, await Render(WithLists() with { References = new([], ["C:/other"], []) })));
    }

    [Fact]
    public async Task ATemporaryPropertyValueIsTakenBackByTheNextEditOfTheText()
    {
        var before = await Render(View);
        var subject = Assert.Single(before.Nodes, node => node.Name == "Subject");
        Assert.True((await Engine.SetPropertyAsync(new(before.Version, subject.Id, "Width", "150"), default)).Success);
        var after = await Render(View + "\n");
        Assert.False(IsSameView(before, after));
        Assert.Equal(80, Assert.Single(after.Nodes, node => node.Name == "Subject").Bounds!.Width);
    }

    [Fact]
    public async Task TextThatCannotBeReadShowsItsErrorAndTheNextEditRenders()
    {
        var before = await Render(View);
        var broken = await Engine.RenderAsync(Request(View.Replace("</Grid>", "")), default);
        Assert.False(broken.Success);
        Assert.False(IsSameView(before, await Render(View)));
    }

    [Fact]
    public async Task ADictionaryThatWasSavedMeanwhileIsReadAgain()
    {
        string outer = Path.Combine(_folder, "Outer.xaml"), inner = Path.Combine(_folder, "Inner.xaml");
        await File.WriteAllTextAsync(outer, $"<ResourceDictionary {Namespaces}><ResourceDictionary.MergedDictionaries><ResourceDictionary Source='Inner.xaml'/></ResourceDictionary.MergedDictionaries></ResourceDictionary>");
        void WriteInner(int width) => File.WriteAllText(inner, $"<ResourceDictionary {Namespaces} xmlns:s='clr-namespace:System;assembly=System.Runtime'><s:Double x:Key='Size'>{width}</s:Double></ResourceDictionary>");
        WriteInner(50);
        string text = $"<Grid {Namespaces}><Grid.Resources><ResourceDictionary Source='{new Uri(outer).AbsoluteUri}'/></Grid.Resources><Border x:Name='Sized' Width='{{StaticResource Size}}'/></Grid>";
        PreviewRequest InFolder(string content) => Request(content) with { Path = Path.Combine(_folder, "View.xaml"), ProjectDirectory = _folder };
        // Files that were there before the render began. The clock that stamps files is a little coarser than the one that is asked.
        await Task.Delay(50);
        var before = await Render(InFolder(text));
        Assert.True(IsSameView(before, await Render(InFolder(text + "\n"))));

        await Task.Delay(50);
        WriteInner(70);
        var after = await Render(InFolder(text));
        Assert.False(IsSameView(before, after));
        Assert.Equal(70, Assert.Single(after.Nodes, node => node.Name == "Sized").Bounds!.Width);
    }
}
