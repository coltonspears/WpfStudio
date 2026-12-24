using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>An answer is used again only while nothing it came from has changed, so every such change has to ask MSBuild once more.</summary>
public sealed class PreviewReferenceCacheTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-ReferenceCache-").FullName;
    private readonly PreviewReferenceCache _cache = new();
    private readonly PreviewReferenceCache.Question _question;
    private PreviewReferenceResolver.Resolution _answer;
    private int _asked;

    public PreviewReferenceCacheTests()
    {
        string app = Write("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"..\\build\\common.props\" /></Project>");
        string shared = Write("Shared/Shared.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("build/common.props", "<Project />");
        Write("App/View.xaml", "");
        string library = Write("lib/Vendor.dll", "library");
        _question = new(app, "Debug", "net10.0-windows");
        _answer = new(new([new(library, "Vendor.dll")], [Path.GetDirectoryName(library)!], []), [app, shared],
            [Path.Combine(_root, "App", "obj", "project.assets.json"), Path.Combine(_root, "later", "Missing.dll")]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Writes a file as if it had been there for a while: one written during the question makes its answer unsure.</summary>
    private string Write(string relative, string text)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-10));
        for (string directory = Path.GetDirectoryName(path)!; directory.Length >= _root.Length; directory = Path.GetDirectoryName(directory)!)
            Directory.SetLastWriteTimeUtc(directory, DateTime.UtcNow.AddMinutes(-10));
        return path;
    }

    private Task<PreviewReferenceSet> ResolveAsync(bool again = false, PreviewReferenceCache.Question? question = null) =>
        _cache.ResolveAsync(question ?? _question, (_, _) =>
        {
            _asked++;
            return Task.FromResult(_answer);
        }, again, CancellationToken.None);

    [Fact]
    public async Task TheSameQuestionIsAskedOnceUntilAskedAgain()
    {
        Assert.Null(_cache.Last(_question));
        Assert.Same(_answer.References, await ResolveAsync());
        Assert.Same(_answer.References, await ResolveAsync());
        Assert.Equal(1, _asked);
        Assert.Same(_answer.References, _cache.Last(_question with { Project = _question.Project.ToUpperInvariant() }));

        await ResolveAsync(again: true);
        Assert.Equal(2, _asked);
        await ResolveAsync(question: _question with { Configuration = "Release" });
        await ResolveAsync(question: _question with { Framework = "net48" });
        Assert.Equal(4, _asked);
    }

    [Theory]
    [InlineData("App/App.csproj")]
    [InlineData("Shared/Shared.csproj")]
    [InlineData("build/common.props")]
    [InlineData("Directory.Build.props")]
    [InlineData("Directory.Packages.props")]
    [InlineData("global.json")]
    [InlineData("NuGet.Config")]
    // Restored, rebuilt, put where a HintPath names it, and put beside a library that may need it.
    [InlineData("App/obj/project.assets.json")]
    [InlineData("lib/Vendor.dll")]
    [InlineData("later/Missing.dll")]
    [InlineData("lib/Vendor.Core.dll")]
    [InlineData("lib/de/Vendor.resources.dll")]
    public async Task AChangeToWhatItCameFromAsksAgain(string file)
    {
        await ResolveAsync();
        Write(file, "<Project><!-- changed --></Project>");
        var before = _answer.References;
        _answer = _answer with { References = new([], [], []) };

        // Still there to draw with, until the new answer is.
        Assert.Same(before, _cache.Last(_question));
        Assert.Same(_answer.References, await ResolveAsync());
        Assert.Equal(2, _asked);
        await ResolveAsync();
        Assert.Equal(2, _asked);
    }

    [Theory]
    [InlineData("App/View.xaml")]
    [InlineData("App/bin/Debug/App.dll")]
    [InlineData("App/obj/App.g.cs")]
    [InlineData("lib/samples/Sample.resources.dll")]
    public async Task EditingAndBuildingDoNot(string file)
    {
        await ResolveAsync();
        Write(file, "changed");
        await ResolveAsync();
        Assert.Equal(1, _asked);
    }

    [Fact]
    public async Task AnAnswerThatIsNotWholeOrNotSureIsNotUsedAgain()
    {
        _answer = _answer with { References = _answer.References with { Warnings = ["Shared.csproj could not be resolved"] } };
        await ResolveAsync();
        await ResolveAsync();
        Assert.Equal(2, _asked);

        // MSBuild has to work out where this import leads, and so nobody else can tell whether it changed.
        _answer = _answer with { References = _answer.References with { Warnings = [] } };
        Write("App/App.csproj", "<Project><Import Project=\"$(Elsewhere)\\common.props\" /></Project>");
        await ResolveAsync();
        await ResolveAsync();
        Assert.Equal(4, _asked);
    }

    [Fact]
    public async Task AFileWrittenDuringTheQuestionMayHaveComeTooLateForIt()
    {
        await _cache.ResolveAsync(_question, (_, _) =>
        {
            File.WriteAllText(Path.Combine(_root, "build", "common.props"), "<Project />");
            File.SetLastWriteTimeUtc(Path.Combine(_root, "build", "common.props"), DateTime.UtcNow.AddSeconds(1));
            return Task.FromResult(_answer);
        }, again: false, CancellationToken.None);
        await ResolveAsync();
        Assert.Equal(1, _asked);
    }
}
