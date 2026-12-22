using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

/// <summary>Reading and writing Test Explorer's playlist files, naming new ones, and finding them in a solution's folder.</summary>
public sealed class TestPlaylistFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-Playlists-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    // What Visual Studio 2022 writes for a playlist of two tests, one of them a theory with two of its cases chosen.
    private const string Version2 = """
        <Playlist Version="2.0">
          <Rule Name="Includes" Match="Any">
            <Rule Match="All">
              <Property Name="Solution" />
              <Rule Match="Any">
                <Rule Match="All">
                  <Property Name="Project" Value="Shop.Tests" />
                  <Rule Match="Any">
                    <Rule Match="All">
                      <Property Name="Namespace" Value="Shop.Tests" />
                      <Rule Match="Any">
                        <Rule Match="All">
                          <Property Name="Class" Value="CartTests" />
                          <Rule Match="Any">
                            <Rule Match="All">
                              <Property Name="TestWithNormalizedFullyQualifiedName" Value="Shop.Tests.CartTests.Adds" />
                              <Rule Match="Any">
                                <Property Name="DisplayName" Value="Adds" />
                              </Rule>
                            </Rule>
                            <Rule Match="All">
                              <Property Name="TestWithNormalizedFullyQualifiedName" Value="Shop.Tests.CartTests.Many" />
                              <Rule Match="Any">
                                <Property Name="DisplayName" Value="Shop.Tests.CartTests.Many(count: 1)" />
                                <Property Name="DisplayName" Value="Shop.Tests.CartTests.Many(count: 2)" />
                              </Rule>
                            </Rule>
                          </Rule>
                        </Rule>
                      </Rule>
                    </Rule>
                  </Rule>
                </Rule>
              </Rule>
            </Rule>
          </Rule>
        </Playlist>
        """;

    [Fact]
    public void AVersion1PlaylistIsWrittenAsTestExplorerWritesItAndReadsBack()
    {
        var text = TestPlaylistFile.Create(["Shop.Tests.CartTests.Adds", "Shop.Tests.CartTests.Removes", "Shop.Tests.CartTests.Adds"]);

        Assert.Equal("<Playlist Version=\"1.0\">\r\n  <Add Test=\"Shop.Tests.CartTests.Adds\" />\r\n  <Add Test=\"Shop.Tests.CartTests.Removes\" />\r\n</Playlist>\r\n", text);
        var playlist = TestPlaylistFile.Parse(Path.Combine("Shop", "Smoke.playlist"), text);
        Assert.Equal("Smoke", playlist.Name);
        Assert.Equal("1.0", playlist.Version);
        Assert.True(playlist.IsVersion1);
        Assert.True(playlist.IsEditable);
        Assert.Empty(playlist.NotUnderstood);
        Assert.Equal([new TestPlaylistTest("Shop.Tests.CartTests.Adds"), new TestPlaylistTest("Shop.Tests.CartTests.Removes")], playlist.Tests);
    }

    [Fact]
    public void APlaylistOnOneLineWithoutAVersionIsVersion1()
    {
        var playlist = TestPlaylistFile.Parse("Smoke.playlist", "<Playlist><Add Test=\"A.B.C\" /><Add Test=\" A.B.D \" /></Playlist>");

        Assert.Equal("1.0", playlist.Version);
        Assert.Equal(["A.B.C", "A.B.D"], playlist.Tests.Select(test => test.Name));
    }

    [Fact]
    public void AVersion2PlaylistIncludesItsTestsByNameWithTheirCases()
    {
        var playlist = TestPlaylistFile.Parse("Chosen.playlist", Version2);

        Assert.Equal("2.0", playlist.Version);
        Assert.False(playlist.IsVersion1);
        Assert.Empty(playlist.NotUnderstood);
        Assert.True(playlist.IsEditable);
        Assert.Equal([new TestPlaylistTest("Shop.Tests.CartTests.Adds"), new TestPlaylistTest("Shop.Tests.CartTests.Many", "(count: 1)"),
            new TestPlaylistTest("Shop.Tests.CartTests.Many", "(count: 2)")], playlist.Tests);
    }

    [Fact]
    public void AVersion2DisplayNameOfItsOwnIsTheCase()
    {
        var playlist = TestPlaylistFile.Parse("Titled.playlist", """
            <Playlist Version="2.0">
              <Rule Name="Includes" Match="Any">
                <Rule Match="All">
                  <Property Name="TestWithNormalizedFullyQualifiedName" Value="Shop.Tests.CartTests.Saves" />
                  <Rule Match="Any"><Property Name="DisplayName" Value="An empty cart is saved" /></Rule>
                </Rule>
              </Rule>
            </Playlist>
            """);

        Assert.Equal([new TestPlaylistTest("Shop.Tests.CartTests.Saves", "An empty cart is saved")], playlist.Tests);
        Assert.Equal("Shop.Tests.CartTests.Saves (An empty cart is saved)", playlist.Tests[0].ToString());
    }

    [Fact]
    public void Version2RulesThatAreMoreThanNamesAreReportedAndTheNamesStillRead()
    {
        var playlist = TestPlaylistFile.Parse("Mixed.playlist", """
            <Playlist Version="2.0">
              <Rule Name="Includes" Match="Any">
                <Rule Match="All">
                  <Property Name="Namespace" Value="Shop.Tests" />
                  <Rule Match="Any">
                    <Rule Match="All"><Property Name="Class" Value="OrderTests" /></Rule>
                    <Rule Match="All"><Property Name="TestWithNormalizedFullyQualifiedName" Value="Shop.Tests.CartTests.Adds" /></Rule>
                  </Rule>
                </Rule>
                <Rule Match="All"><Property Name="Trait" Value="Category[Slow]" /></Rule>
              </Rule>
              <Rule Name="Excludes" Match="Any">
                <Rule Match="All"><Property Name="Class" Value="FlakyTests" /></Rule>
              </Rule>
              <Rule Name="Empty" Match="Any" />
              <Comment>kept by someone</Comment>
            </Playlist>
            """);

        Assert.Equal([new TestPlaylistTest("Shop.Tests.CartTests.Adds")], playlist.Tests);
        Assert.Equal(["every test of the class Shop.Tests.OrderTests", "tests with the trait Category[Slow]", "a rule that leaves tests out (Excludes)", "an element <Comment>"],
            playlist.NotUnderstood);
        Assert.False(playlist.IsEditable);
        var refused = Assert.Throws<InvalidOperationException>(() => TestPlaylistFile.Edit(playlist, "", ["Shop.Tests.CartTests.Removes"], []));
        Assert.Contains("change it in Visual Studio", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AVersion2PlaylistOfNamesIsWrittenAgainAsVersion1()
    {
        var playlist = TestPlaylistFile.Parse("Chosen.playlist", Version2);

        var text = TestPlaylistFile.Edit(playlist, Version2, ["Shop.Tests.CartTests.Removes"], [TestPlaylistFile.KeyOf("Shop.Tests.CartTests.Adds")]);

        var written = TestPlaylistFile.Parse("Chosen.playlist", text);
        Assert.Equal("1.0", written.Version);
        Assert.Equal(["Shop.Tests.CartTests.Many", "Shop.Tests.CartTests.Removes"], written.Tests.Select(test => test.ToString()));
    }

    [Fact]
    public void EditingAVersion1PlaylistKeepsWhatItDoesNotUnderstand()
    {
        const string text = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Playlist Version=\"1.0\">\r\n  <!-- the smoke tests -->\r\n  <Add Test=\"A.B.Many(1)\" />\r\n"
            + "  <Add Test=\"A.B.Many(2)\" />\r\n  <Group Name=\"Later\" />\r\n  <Add Test=\"A.B.Keeps\" />\r\n</Playlist>\r\n";
        var playlist = TestPlaylistFile.Parse("Smoke.playlist", text);
        Assert.Equal(["an element <Group>"], playlist.NotUnderstood);
        Assert.True(playlist.IsEditable);
        Assert.Equal([new TestPlaylistTest("A.B.Many", "(1)"), new TestPlaylistTest("A.B.Many", "(2)"), new TestPlaylistTest("A.B.Keeps")], playlist.Tests);

        var edited = TestPlaylistFile.Edit(playlist, text, ["A.B.Adds", "A.B.Keeps"], [TestPlaylistFile.KeyOf("A.B.Many")]);

        Assert.Equal("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Playlist Version=\"1.0\">\r\n  <!-- the smoke tests -->\r\n  <Group Name=\"Later\" />\r\n"
            + "  <Add Test=\"A.B.Keeps\" />\r\n  <Add Test=\"A.B.Adds\" />\r\n</Playlist>\r\n", edited);
    }

    [Fact]
    public void TheArgumentsOfACaseAreTakenOffTheTestsName()
    {
        Assert.Equal(new TestPlaylistTest("Shop.CartTests.Many", "(1, \"a)b\")"), TestPlaylistFile.Split("Shop.CartTests.Many(1, \"a)b\")"));
        // An NUnit fixture's arguments stand before the method and stay in the name.
        Assert.Equal(new TestPlaylistTest("Shop.CartFixture(\"eu\").Adds", "(2)"), TestPlaylistFile.Split("Shop.CartFixture(\"eu\").Adds(2)"));
        Assert.Equal(new TestPlaylistTest("Shop.CartTests.Adds"), TestPlaylistFile.Split(" Shop.CartTests.Adds "));
    }

    [Theory]
    [InlineData("Shop.Box<System.Int32>.Adds", "Shop.Box.Adds")]
    [InlineData("Shop.Box`1.Adds", "Shop.Box.Adds")]
    [InlineData("Shop.Box<Dictionary<string, List<int>>>.Adds", "Shop.Box.Adds")]
    [InlineData("Shop.Outer+Inner.Adds", "Shop.Outer.Inner.Adds")]
    [InlineData("Shop.CartFixture(\"eu\").Adds", "Shop.CartFixture.Adds")]
    [InlineData("Shop.CartTests.Many(1, 2)", "Shop.CartTests.Many")]
    public void NamesWithGenericsNestingAndArgumentsMatchThePanesNames(string written, string key) => Assert.Equal(key, TestPlaylistFile.KeyOf(written));

    [Fact]
    public void AGenericTestsNameSplitsOnlyAtItsArguments()
    {
        var test = TestPlaylistFile.Split("Shop.Box<System.Int32>.Adds(1)");

        Assert.Equal(new TestPlaylistTest("Shop.Box<System.Int32>.Adds", "(1)"), test);
        Assert.Equal("Shop.Box.Adds", test.Key);
    }

    [Theory]
    [InlineData("<Playlist", "cannot be read as XML")]
    [InlineData("<Tests><Add Test=\"A.B.C\" /></Tests>", "does not start with <Playlist>")]
    [InlineData("<!DOCTYPE Playlist [<!ENTITY a \"aaaa\">]><Playlist><Add Test=\"&a;\" /></Playlist>", "cannot be read as XML")]
    public void WhatIsNotAPlaylistIsRefusedWithAReason(string text, string reason)
    {
        var refused = Assert.Throws<InvalidDataException>(() => TestPlaylistFile.Parse("Other.playlist", text));
        Assert.Contains(reason, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Smoke", null)]
    [InlineData("  ", "Type a name for the playlist.")]
    [InlineData("a/b", "A file name cannot hold the character /.")]
    [InlineData("What?", "A file name cannot hold the character ?.")]
    [InlineData("Nightly.", "A file name cannot end with a dot.")]
    [InlineData("con", "Windows keeps the name con for a device. Choose another.")]
    [InlineData("LPT1.tests", "Windows keeps the name LPT1 for a device. Choose another.")]
    [InlineData("nightly", "There is a playlist named nightly already.")]
    public void ANewPlaylistsNameIsCheckedAsItIsTyped(string name, string? problem) => Assert.Equal(problem, TestPlaylistFile.NameProblem(name, ["Nightly", "Smoke tests"]));

    [Fact]
    public void ATooLongNameIsRefused() => Assert.StartsWith("Choose a shorter name", TestPlaylistFile.NameProblem(new string('a', 101), []), StringComparison.Ordinal);

    [Fact]
    public void PlaylistsAreFoundInTheSolutionsFolderButNotInBuildOutputOrVersionControl()
    {
        foreach (var path in new[] { "Smoke.playlist", "tests/Nightly.PLAYLIST", "bin/Debug/Copied.playlist", "obj/Copied.playlist", ".git/Kept.playlist",
            "tests/Shop.Tests/obj/Copied.playlist", "tests/Notes.playlist.txt", "packages/Some.playlist" })
        {
            var full = Path.Combine(_root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "<Playlist />");
        }

        var (paths, isCut) = TestPlaylistFile.Find(_root);

        Assert.Equal([Path.Combine(_root, "Smoke.playlist"), Path.Combine(_root, "tests", "Nightly.PLAYLIST")], paths);
        Assert.False(isCut);
    }

    [Fact]
    public void TheSearchStopsAfterEnoughPlaylistsAndSaysSo()
    {
        for (int i = 0; i < TestPlaylistFile.MaximumFiles + 5; i++) File.WriteAllText(Path.Combine(_root, $"List{i:D3}.playlist"), "<Playlist />");

        var (paths, isCut) = TestPlaylistFile.Find(_root);

        Assert.Equal(TestPlaylistFile.MaximumFiles, paths.Count);
        Assert.Equal(Path.Combine(_root, "List000.playlist"), paths[0]);
        Assert.True(isCut);
        Assert.Empty(TestPlaylistFile.Find(Path.Combine(_root, "gone")).Paths);
    }

    [Fact]
    public async Task APlaylistIsReadFromDisk()
    {
        var path = Path.Combine(_root, "Smoke.playlist");
        await File.WriteAllBytesAsync(path, TestPlaylistFile.Encode(TestPlaylistFile.Create(["A.B.C"])));

        var playlist = await TestPlaylistFile.ReadAsync(path);

        Assert.Equal(path, playlist.Path);
        Assert.Equal([new TestPlaylistTest("A.B.C")], playlist.Tests);
        Assert.NotEqual(0xEF, (await File.ReadAllBytesAsync(path))[0]);
    }

    [Fact]
    public async Task PlaylistsOpenedBeforeAreRememberedPerWorkspaceTheLatestFirst()
    {
        var store = new TestPlaylistStore(Path.Combine(_root, "profile"));
        var workspace = Path.Combine(_root, "Shop.sln");
        string first = Path.Combine(_root, "First.playlist"), second = Path.Combine(_root, "Second.playlist");
        File.WriteAllText(first, "<Playlist />");
        File.WriteAllText(second, "<Playlist />");

        await store.RememberAsync(workspace, first);
        await store.RememberAsync(workspace, second);
        await store.RememberAsync(workspace, first);

        Assert.Equal([first, second], await store.LoadAsync(workspace));
        Assert.Empty(await store.LoadAsync(Path.Combine(_root, "Other.sln")));
        File.Delete(second);
        Assert.Equal([first], await store.LoadAsync(workspace));
    }
}
