using WpfStudio.Core.EditorConfig;

namespace WpfStudio.Core.Tests;

/// <summary>Glob cases pinned to the EditorConfig specification and its reference test suite (editorconfig-core-test, glob/).</summary>
public sealed class EditorConfigTests
{
    private static bool Matches(string section, string relativePath) => EditorConfigGlob.Parse(section, ignoreCase: false).IsMatch(relativePath);

    [Theory]
    // * does not cross folders; a name without a slash matches the file name at any depth.
    [InlineData("a*e.c", "ace.c", true)]
    [InlineData("a*e.c", "abcde.c", true)]
    [InlineData("a*e.c", "a/e.c", false)]
    [InlineData("*.cs", "Program.cs", true)]
    [InlineData("*.cs", "src/deep/Program.cs", true)]
    [InlineData("*.cs", "Program.csx", false)]
    [InlineData("*", "any/file.txt", true)]
    [InlineData("Bar/*", "Bar/foo.txt", true)]
    [InlineData("Bar/*", "Bar/sub/foo.txt", false)]
    [InlineData("Bar/*", "x/Bar/foo.txt", false)]
    [InlineData("/Bar/*.txt", "Bar/foo.txt", true)]
    // ? is one character.
    [InlineData("som?.c", "some.c", true)]
    [InlineData("som?.c", "som.c", false)]
    [InlineData("som?.c", "someo.c", false)]
    [InlineData("som?.c", "som/.c", false)]
    // Sets, negated sets and ranges in sets.
    [InlineData("[ab].a", "a.a", true)]
    [InlineData("[ab].a", "b.a", true)]
    [InlineData("[ab].a", "c.a", false)]
    [InlineData("[!ab].b", "c.b", true)]
    [InlineData("[!ab].b", "a.b", false)]
    [InlineData("[d-g].c", "f.c", true)]
    [InlineData("[d-g].c", "h.c", false)]
    [InlineData("[!d-g].d", "h.d", true)]
    [InlineData("[!d-g].d", "e.d", false)]
    [InlineData("[abd-g].e", "b.e", true)]
    [InlineData("[abd-g].e", "e.e", true)]
    [InlineData("[abd-g].e", "c.e", false)]
    [InlineData("[-ab].f", "-.f", true)]
    [InlineData("[-ab].f", "c.f", false)]
    [InlineData(@"[\]ab].g", "].g", true)]
    [InlineData(@"[\]ab].g", "a.g", true)]
    // A set with a slash in it is literal text.
    [InlineData("ab[e/]cd.i", "ab[e/]cd.i", true)]
    [InlineData("ab[e/]cd.i", "abecd.i", false)]
    // Alternatives, nested alternatives, and braces that are literal text.
    [InlineData("*.{py,js}", "test.py", true)]
    [InlineData("*.{py,js}", "test.js", true)]
    [InlineData("*.{py,js}", "test.cs", false)]
    [InlineData("*.{cs,{xaml,xml}}", "a.xml", true)]
    [InlineData("*.{cs,{xaml,xml}}", "a.cs", true)]
    [InlineData("*.{cs,{xaml,xml}}", "a.json", false)]
    [InlineData("*.{js}", "test.{js}", true)]
    [InlineData("*.{js}", "test.js", false)]
    [InlineData("{single}.b", "{single}.b", true)]
    [InlineData("{single}.b", "single.b", false)]
    [InlineData("{.f", "{.f", true)]
    [InlineData("{word,{also},this}.g", "word.g", true)]
    [InlineData("{word,{also},this}.g", "{also}.g", true)]
    [InlineData("{word,{also},this}.g", "this.g", true)]
    [InlineData("{word,{also},this}.g", "also.g", false)]
    [InlineData("{a,b}{c,d}.k", "bc.k", true)]
    [InlineData("{a,b}{c,d}.k", "ab.k", false)]
    // Number ranges: whole numbers between the bounds, without leading zeros.
    [InlineData("{3..120}", "3", true)]
    [InlineData("{3..120}", "15", true)]
    [InlineData("{3..120}", "120", true)]
    [InlineData("{3..120}", "1", false)]
    [InlineData("{3..120}", "121", false)]
    [InlineData("{3..120}", "060", false)]
    [InlineData("{3..120}", "x", false)]
    [InlineData("file{-3..3}.txt", "file-2.txt", true)]
    [InlineData("file{-3..3}.txt", "file4.txt", false)]
    [InlineData("{aardvark..antelope}", "{aardvark..antelope}", true)]
    [InlineData("{aardvark..antelope}", "anteater", false)]
    // ** crosses folders, and /**/ also matches a single slash.
    [InlineData("a**z.c", "a/z.c", true)]
    [InlineData("a**z.c", "amnz.c", true)]
    [InlineData("a**z.c", "am/nz.c", true)]
    [InlineData("a**z.c", "a/mn/z.c", true)]
    [InlineData("b/**z.c", "b/z.c", true)]
    [InlineData("b/**z.c", "b/mnz.c", true)]
    [InlineData("b/**z.c", "b/mn/z.c", true)]
    [InlineData("b/**z.c", "bmnz.c", false)]
    [InlineData("d/**/z.c", "d/z.c", true)]
    [InlineData("d/**/z.c", "d/mn/z.c", true)]
    [InlineData("d/**/z.c", "d/mn/op/z.c", true)]
    [InlineData("d/**/z.c", "dz.c", false)]
    [InlineData("**/Views/*.xaml", "Views/A.xaml", true)]
    [InlineData("**/Views/*.xaml", "src/App/Views/A.xaml", true)]
    [InlineData("**/Views/*.xaml", "src/App/Views/Sub/A.xaml", false)]
    // Regular-expression characters are literal text.
    [InlineData("a+b(c).txt", "a+b(c).txt", true)]
    [InlineData("a.b", "axb", false)]
    public void GlobsMatchAsTheSpecificationSays(string section, string path, bool expected) => Assert.Equal(expected, Matches(section, path));

    [Fact]
    public void GlobsIgnoreCaseOnlyWhenAsked()
    {
        Assert.False(EditorConfigGlob.Parse("*.CS", ignoreCase: false).IsMatch("a.cs"));
        Assert.True(EditorConfigGlob.Parse("*.CS", ignoreCase: true).IsMatch("a.cs"));
    }

    [Fact]
    public void ParserReadsRootSectionsCommentsAndLowerCaseKeys()
    {
        var file = EditorConfigFile.Parse("/x/.editorconfig", """
            # comment
            ; another comment
            ROOT = TRUE

            [*.cs]
            Indent_Style = Tab
            indent_size=2
            not a property
            [*.md]
            trim_trailing_whitespace = false # not a comment: the specification has none at line ends
            """, ignoreCase: false);
        Assert.True(file.IsRoot);
        Assert.Equal(2, file.Sections.Count);
        Assert.Equal([new("indent_style", "Tab"), new KeyValuePair<string, string>("indent_size", "2")], file.Sections[0].Properties);
        Assert.Equal("false # not a comment: the specification has none at line ends", file.Sections[1].Properties[0].Value);
    }

    [Fact]
    public void RootInsideASectionIsAnOrdinaryProperty()
    {
        var file = EditorConfigFile.Parse("/x/.editorconfig", "[*]\nroot = true\n", ignoreCase: false);
        Assert.False(file.IsRoot);
    }

    [Fact]
    public void NearerFilesAndLaterSectionsWinAndRootStopsTheSearch()
    {
        using var folder = new TempFolder();
        folder.Write(".editorconfig", "[*]\nindent_style = space\nindent_size = 8\nend_of_line = crlf\ncharset = latin1\n");
        folder.Write("repo/.editorconfig", "root = true\n[*]\nindent_size = 4\ninsert_final_newline = true\n[*.cs]\nindent_size = 2\n[*.cs]\nindent_size = 3\n");
        folder.Write("repo/src/.editorconfig", "[*.cs]\ntab_width = 6\ninsert_final_newline = unset\n");
        var resolver = new EditorConfigResolver(ignoreCase: false);

        var properties = resolver.Resolve(folder.Path("repo/src/App/Program.cs"));

        Assert.Equal(3, properties.IndentSize); // The later [*.cs] section of the same file wins.
        Assert.Equal(6, properties.TabWidth);
        Assert.Null(properties.InsertFinalNewline); // unset removes what a file above said.
        Assert.Null(properties.EndOfLine); // The file above the root is not read.
        Assert.Null(properties.Charset);
        Assert.Null(properties.UseTabs);
        Assert.Equal(folder.Path("repo/.editorconfig"), properties.SourceOf("indent_size"));

        var other = resolver.Resolve(folder.Path("repo/readme.txt"));
        Assert.Equal(4, other.IndentSize);
        Assert.True(other.InsertFinalNewline);
    }

    [Fact]
    public void AResolverSeesAnEditedFile()
    {
        using var folder = new TempFolder();
        folder.Write(".editorconfig", "root = true\n[*]\nindent_size = 2\n");
        var resolver = new EditorConfigResolver(ignoreCase: false);
        Assert.Equal(2, resolver.Resolve(folder.Path("a.cs")).IndentSize);
        folder.Write(".editorconfig", "root = true\n[*]\nindent_size = 4\nindent_style = tab\n");
        File.SetLastWriteTimeUtc(folder.Path(".editorconfig"), DateTime.UtcNow.AddMinutes(1));
        var properties = resolver.Resolve(folder.Path("a.cs"));
        Assert.True(properties.UseTabs);
        Assert.Equal(4, properties.IndentSize);
    }

    [Fact]
    public void SectionsWithASlashAreAnchoredAtTheirFile()
    {
        using var folder = new TempFolder();
        folder.Write(".editorconfig", "root = true\n[src/*.cs]\nindent_size = 2\n[/tests/**.cs]\nindent_size = 8\n");
        var resolver = new EditorConfigResolver(ignoreCase: false);
        Assert.Equal(2, resolver.Resolve(folder.Path("src/A.cs")).IndentSize);
        Assert.Null(resolver.Resolve(folder.Path("src/deep/A.cs")).IndentSize);
        Assert.Null(resolver.Resolve(folder.Path("other/src/A.cs")).IndentSize);
        Assert.Equal(8, resolver.Resolve(folder.Path("tests/x/y/A.cs")).IndentSize);
    }

    [Theory]
    [InlineData("indent_style = tab\ntab_width = 8", 8, 8)]
    [InlineData("indent_style = tab", null, null)]
    [InlineData("indent_size = tab\ntab_width = 3", 3, 3)]
    [InlineData("indent_size = 2", 2, 2)]
    [InlineData("indent_size = 2\ntab_width = 8", 2, 8)]
    [InlineData("indent_size = two", null, null)]
    public void IndentSizeAndTabWidthFollowEachOther(string properties, int? size, int? width)
    {
        var parsed = Resolve(properties);
        Assert.Equal(size, parsed.IndentSize);
        Assert.Equal(width, parsed.TabWidth);
    }

    [Fact]
    public void TypedValuesIgnoreCase()
    {
        var properties = Resolve("end_of_line = CRLF\ninsert_final_newline = TRUE\ntrim_trailing_whitespace = False\ncharset = UTF-8-BOM\nmax_line_length = 100\ngenerated_code = true");
        Assert.Equal("\r\n", properties.EndOfLine);
        Assert.True(properties.InsertFinalNewline);
        Assert.False(properties.TrimTrailingWhitespace);
        Assert.Equal("utf-8-bom", properties.Charset);
        Assert.Equal(100, properties.MaxLineLength);
        Assert.True(properties.IsGeneratedCode);
        Assert.Null(Resolve("max_line_length = off").MaxLineLength);
    }

    [Fact]
    public void IndentationFallsBackToTheEditorSettingsForWhatTheFileDoesNotSay()
    {
        Assert.Equal(new EditorIndentation(4, true, null), EditorIndentation.Resolve(null, 4, true));
        var tabs = EditorIndentation.Resolve(Resolve("indent_style = tab\ntab_width = 8"), 4, true);
        Assert.False(tabs.UseSpaces);
        Assert.Equal(8, tabs.Size);
        Assert.Equal("Tabs: 8", tabs.Label);
        Assert.Equal("/x/.editorconfig", tabs.Source);
        var sizeOnly = EditorIndentation.Resolve(Resolve("indent_size = 2"), 4, false);
        Assert.False(sizeOnly.UseSpaces);
        Assert.Equal(2, sizeOnly.Size);
        Assert.Equal("Spaces: 2", EditorIndentation.Resolve(Resolve("indent_style = space\nindent_size = 2"), 4, false).Label);
    }

    private static EditorConfigProperties Resolve(string properties)
    {
        var file = EditorConfigFile.Parse("/x/.editorconfig", "[*]\n" + properties + "\n", ignoreCase: false);
        return new(file.Sections[0].Properties.ToDictionary(pair => pair.Key, pair => new EditorConfigValue(pair.Value, file.Path)));
    }

    internal sealed class TempFolder : IDisposable
    {
        private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WpfStudio.EditorConfig", Guid.NewGuid().ToString("N"));
        public TempFolder() => Directory.CreateDirectory(_root);
        public string Path(string relative) => System.IO.Path.GetFullPath(System.IO.Path.Combine(_root, relative));

        public void Write(string relative, string text)
        {
            var path = Path(relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException) { }
        }
    }
}
