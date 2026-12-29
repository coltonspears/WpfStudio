using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Documents;

namespace WpfStudio.Shell.Tests;

public sealed class FileTypeTests
{
    [Theory]
    [InlineData("App.csproj", "Project file", "XML")]
    [InlineData("App.CSPROJ", "Project file", "XML")]
    [InlineData("Directory.Build.props", "XML", "XML")]
    [InlineData("App.slnx", "Solution file", "XML")]
    [InlineData("App.sln", "Solution file", "Solution")]
    [InlineData("App.config", "Configuration", "XML")]
    [InlineData("notes.md", "Markdown", "Markdown")]
    [InlineData("people.csv", "CSV", "CSV")]
    [InlineData("LICENSE", "Plain text", "Plain text")]
    [InlineData("data.unknown", "Plain text", "Plain text")]
    [InlineData(null, "Plain text", "Plain text")]
    public void AFileIsNamedByItsExtension(string? path, string label, string language)
    {
        var type = FileTypes.For(path);
        Assert.Equal((label, language, FileOpening.Text), (type.Label, type.Language, type.Opening));
    }

    [Theory]
    [InlineData("logo.png", FileOpening.Image)]
    [InlineData("logo.BMP", FileOpening.Image)]
    [InlineData("photo.jpg", FileOpening.Image)]
    [InlineData("photo.jpeg", FileOpening.Image)]
    [InlineData("app.ico", FileOpening.Image)]
    [InlineData("app.dll", FileOpening.Binary)]
    [InlineData("logo.svg", FileOpening.Text)]
    public void AFileOpensAsWhatItHolds(string path, FileOpening opening) => Assert.Equal(opening, FileTypes.For(path).Opening);

    [Fact]
    public void EveryNamedHighlightingExists()
    {
        string[] names = [".cs", ".xaml", ".sql", ".sln", ".il", ".slnx", ".slnf", ".csproj", ".xml", ".json", ".js", ".html", ".css", ".ps1", ".md"];
        Assert.All(names, name => Assert.NotNull(SyntaxHighlightingSelector.For("file" + name)));
        Assert.Null(SyntaxHighlightingSelector.For("people.csv"));
    }

    [Fact]
    public void TheOpenDialogOffersProjectsAndImages()
    {
        var filters = FileTypes.OpenFilter.Split('|');
        Assert.Equal(0, filters.Length % 2);
        Assert.Contains("*.csproj", filters[1].Split(';'));
        Assert.Contains("*.sln", filters[1].Split(';'));
        var images = filters[Array.IndexOf(filters, "Images") + 1].Split(';');
        Assert.Superset(new HashSet<string> { "*.png", "*.bmp", "*.jpg" }, images.ToHashSet());
        Assert.Equal("*.*", filters[^1]);
    }

    [Theory]
    [InlineData("Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"App\", \"src\\App\\App.csproj\", \"{11111111-2222-3333-4444-555555555555}\"", "Project", "Keyword")]
    [InlineData("Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"App\", \"src\\App\\App.csproj\", \"{11111111-2222-3333-4444-555555555555}\"", "App", "Name")]
    [InlineData("Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"App\", \"src\\App\\App.csproj\", \"{11111111-2222-3333-4444-555555555555}\"", "{11111111", "Identifier")]
    [InlineData("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution", "GlobalSection", "Keyword")]
    [InlineData("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution", "SolutionConfigurationPlatforms", "Section")]
    [InlineData("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution", "preSolution", "Section")]
    [InlineData("# Visual Studio Version 17", "Visual", "Comment")]
    [InlineData("VisualStudioVersion = 17.0.31903.59", "VisualStudioVersion", "Setting")]
    [InlineData("VisualStudioVersion = 17.0.31903.59", "17.0", "Version")]
    [InlineData("Microsoft Visual Studio Solution File, Format Version 12.00", "12.00", "Version")]
    public void ASolutionIsColouredByWhatItsPartsAre(string line, string part, string color)
    {
        var highlighter = new DocumentHighlighter(new TextDocument(line), OwnHighlighting.For(OwnHighlighting.Solution));
        var at = line.IndexOf(part, StringComparison.Ordinal);
        var sections = highlighter.HighlightLine(1).Sections.Where(section => section.Offset <= at && section.Offset + section.Length > at).ToArray();
        Assert.Equal(color, sections[^1].Color.Name);
    }
}
