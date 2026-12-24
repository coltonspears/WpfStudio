using System.IO;
using System.Xml.Linq;
using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>What a view of a built project finds by a relative or rooted address: the build's copy, or a file saved since.</summary>
public sealed class PreviewProjectFilesTests : IDisposable
{
    private const string Namespaces = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:local='clr-namespace:WpfStudio.PreviewFixture'";
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "CompiledFixture");
    private readonly string _project = Directory.CreateTempSubdirectory("WpfStudio.ProjectFiles.").FullName;
    private long _version;

    public PreviewProjectFilesTests()
    {
        // As on a user's disk: the sources in the project's folder, and the build in a folder of its own.
        foreach (string file in Directory.EnumerateFiles(Fixture, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(Fixture, file);
            string target = Path.Combine(_project, relative.StartsWith("Theme", StringComparison.Ordinal) ? relative : Path.Combine("bin", relative));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    public void Dispose() => Directory.Delete(_project, recursive: true);

    private PreviewRequest View(string text) => new(Path.Combine(_project, "Views", "View.xaml"), text, ++_version, 400, 300,
        Path.Combine(_project, "bin", "WpfStudio.PreviewFixture.dll"), _project);

    private static string Merging(string source, string content, string type = "ResourceDictionary") =>
        $"<UserControl {Namespaces}><UserControl.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><{type} Source='{source}'/></ResourceDictionary.MergedDictionaries></ResourceDictionary></UserControl.Resources>{content}</UserControl>";

    private const string TokenText = "<TextBlock x:Name='Subject' Text='{Binding Label, Source={StaticResource LocalToken}}'/>";
    private const string AccentText = "<TextBlock x:Name='Subject' Foreground='{StaticResource LocalAccent}'/>";

    private static string Errors(PreviewSnapshot snapshot) => string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message));

    private static async Task<string?> ValueAsync(PreviewClient client, PreviewSnapshot snapshot, string property)
    {
        Assert.True(snapshot.Success, Errors(snapshot));
        var subject = Assert.Single(snapshot.Nodes, node => node.Name == "Subject");
        return (await client.InspectAsync(new(snapshot.Version, subject.Id))).Properties.FirstOrDefault(value => value.Name == property)?.Value;
    }

    /// <summary>Writes a source file as an editor would after the build: with a later time than the build's.</summary>
    private void Save(string relative, string text)
    {
        string path = Path.Combine(_project, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
    }

    private static string Dictionary(string content) => $"<ResourceDictionary {Namespaces}>{content}</ResourceDictionary>";

    [Fact]
    public async Task ABuiltDictionaryIsFoundByEveryAddressCompiledXamlAccepts()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        foreach (string source in new[]
        {
            "../Theme/Local.xaml", "/Theme/Local.xaml", "/WpfStudio.PreviewFixture;component/Theme/Local.xaml",
            "pack://application:,,,/Theme/Local.xaml", "pack://application:,,,/WpfStudio.PreviewFixture;component/Theme/Local.xaml"
        })
        {
            // Local.xaml names a type of the project's without its assembly, which only the build's copy can do as it is.
            var snapshot = await client.RenderAsync(View(Merging(source, TokenText)));
            Assert.True(snapshot.Success, source + ": " + Errors(snapshot));
            Assert.Equal("Project-local resource", await ValueAsync(client, snapshot, "Text"));
        }
    }

    [Fact]
    public async Task APictureIsFoundInTheBuildAndANewOneOnDisk()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        File.Copy(Path.Combine(_project, "Theme", "Dot.png"), Path.Combine(_project, "Theme", "Added.png"));
        foreach (var (address, scheme) in new[] { ("/Theme/Dot.png", "pack://"), ("../Theme/Dot.png", "pack://"), ("/Theme/Added.png", "file:///"), ("../Theme/Added.png", "file:///") })
        {
            foreach (string content in new[]
            {
                $"<Image x:Name='Subject' Source='{address}'/>",
                $"<Image x:Name='Subject'><Image.Style><Style TargetType='Image'><Setter Property='Source' Value='{address}'/></Style></Image.Style></Image>"
            })
            {
                var snapshot = await client.RenderAsync(View($"<Grid {Namespaces}>{content}</Grid>"));
                string? source = await ValueAsync(client, snapshot, "Source");
                Assert.StartsWith(scheme, source, StringComparison.Ordinal);
                Assert.EndsWith(Path.GetFileName(address), source, StringComparison.OrdinalIgnoreCase);
            }
        }
        // A text that only looks like an address stays a text.
        var text = await client.RenderAsync(View($"<TextBlock {Namespaces} x:Name='Subject' Text='/Theme/Added.png'/>"));
        Assert.Equal("/Theme/Added.png", await ValueAsync(client, text, "Text"));
    }

    [Fact]
    public async Task ADictionarySavedAfterTheBuildIsReadFromDisk()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        string view = Merging("/Theme/Local.xaml", TokenText);
        Assert.Equal("Project-local resource", await ValueAsync(client, await client.RenderAsync(View(view)), "Text"));

        // Everything only compiled XAML may have: a class, x:Shared, and a project type without its assembly.
        Save("Theme/Local.xaml", $"<ResourceDictionary {Namespaces} x:Class='WpfStudio.PreviewFixture.Theme.Local'><local:FixtureToken x:Key='LocalToken' x:Shared='False' Label='Saved'/></ResourceDictionary>");
        Assert.Equal("Saved", await ValueAsync(client, await client.RenderAsync(View(view)), "Text"));

        Save("Theme/Local.xaml", Dictionary("<local:FixtureToken x:Key='LocalToken' Label='Saved again'/>"));
        Assert.Equal("Saved again", await ValueAsync(client, await client.RenderAsync(View(view)), "Text"));

        Save("Theme/Local.xaml", Dictionary("<local:NotBuiltYet x:Key='LocalToken'/>"));
        var failed = await client.RenderAsync(View(view));
        Assert.False(failed.Success);
        Assert.Contains("Theme/Local.xaml is newer than the last build and could not be read", Errors(failed), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChangeInADictionaryMergedByAnotherIsSeenToo()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        // Not in the build: the theme, which merges one that is and one that is not.
        Save("Theme/New theme.xaml", Dictionary("<ResourceDictionary.MergedDictionaries><ResourceDictionary Source='Local.xaml'/><ResourceDictionary Source='/Theme/More.xaml'/></ResourceDictionary.MergedDictionaries>"));
        Save("Theme/More.xaml", Dictionary("<local:FixtureToken x:Key='MoreToken' Label='More'/>"));
        string view = Merging("../Theme/New theme.xaml", "<StackPanel><TextBlock Text='{Binding Label, Source={StaticResource MoreToken}}'/>" + AccentText + "</StackPanel>");
        Assert.Equal("#FF123456", await ValueAsync(client, await client.RenderAsync(View(view)), "Foreground"));

        Save("Theme/Local.xaml", Dictionary("<SolidColorBrush x:Key='LocalAccent' Color='#FF654321'/>"));
        Assert.Equal("#FF654321", await ValueAsync(client, await client.RenderAsync(View(view)), "Foreground"));

        Save("Theme/More.xaml", Dictionary("<ResourceDictionary.MergedDictionaries><ResourceDictionary Source='New theme.xaml'/></ResourceDictionary.MergedDictionaries>"));
        var circular = await client.RenderAsync(View(view));
        Assert.False(circular.Success);
        Assert.Contains("merges itself", Errors(circular), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADictionaryClassOfTheProjectsLoadsFromTheBuildUnlessTheFileCanBeReadAsItIs()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        string token = Merging("/Theme/Local.xaml", TokenText, "local:FixtureDictionary");
        string accent = Merging("/Theme/Local.xaml", AccentText, "local:FixtureDictionary");
        Assert.Equal("Project-local resource", await ValueAsync(client, await client.RenderAsync(View(token)), "Text"));

        Save("Theme/Local.xaml", Dictionary("<local:FixtureToken x:Key='LocalToken' Label='Saved'/>"));
        Assert.Equal("Project-local resource", await ValueAsync(client, await client.RenderAsync(View(token)), "Text"));

        Save("Theme/Local.xaml", "<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'><SolidColorBrush x:Key='LocalAccent' Color='#FF654321'/></ResourceDictionary>");
        Assert.Equal("#FF654321", await ValueAsync(client, await client.RenderAsync(View(accent)), "Foreground"));
    }

    [Fact]
    public async Task SharedIsLeftOutOfTheViewsOwnResourcesAndReported()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        var snapshot = await client.RenderAsync(View($"<Grid {Namespaces}><Grid.Resources><local:FixtureToken x:Key='LocalToken' x:Shared='False' Label='Own'/></Grid.Resources>{TokenText}</Grid>"));
        Assert.Equal("Own", await ValueAsync(client, snapshot, "Text"));
        Assert.Contains(snapshot.Diagnostics, diagnostic => diagnostic.Severity == "Information" && diagnostic.Message.StartsWith("x:Shared is omitted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AThemeVariantFindsItsDictionariesAsTheViewDoes()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        string theme = Dictionary("<ResourceDictionary.MergedDictionaries><ResourceDictionary Source='/Theme/Local.xaml'/></ResourceDictionary.MergedDictionaries><local:FixtureToken x:Key='ThemeToken' x:Shared='False'/>");
        var request = View($"<Grid {Namespaces}>{TokenText}</Grid>") with { Variant = new(ThemePath: Path.Combine(_project, "Theme", "Dark.xaml"), ThemeText: theme) };
        Assert.Equal("Project-local resource", await ValueAsync(client, await client.RenderAsync(request), "Text"));

        Save("Theme/Local.xaml", Dictionary("<local:FixtureToken x:Key='LocalToken' Label='Saved'/>"));
        Assert.Equal("Saved", await ValueAsync(client, await client.RenderAsync(request with { Version = ++_version }), "Text"));
    }

    [Fact]
    public async Task ABindingInAProjectViewStillNamesTheViewsFile()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        string text = $"<Grid {Namespaces} DataContext='{{x:Static local:BindingSourceData.Instance}}'><TextBlock x:Name='Subject' Text='{{Binding Primary}}'/></Grid>";
        var request = View(text);
        var snapshot = await client.RenderAsync(request);
        Assert.True(snapshot.Success, Errors(snapshot));
        var subject = Assert.Single(snapshot.Nodes, node => node.Name == "Subject");
        var property = Assert.Single((await client.InspectAsync(new(snapshot.Version, subject.Id))).Properties, value => value.Name == "Text");
        var declaration = Assert.Single(property.BindingSources!.Declarations);
        var authored = (System.Xml.IXmlLineInfo)XDocument.Parse(text, LoadOptions.SetLineInfo).Descendants().Last().Attribute("Text")!;
        Assert.Equal(new InspectionSourceHint(new Uri(request.Path).AbsoluteUri, authored.LineNumber, authored.LinePosition), declaration.Source);
    }
}
