using WpfStudio.Core.Scratchpad;

namespace WpfStudio.Core.Tests.Scratchpad;

/// <summary>The scratchpads folder: names, the list, rename and delete, all kept inside the folder.</summary>
public sealed class ScratchpadStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ScratchpadStore-" + Guid.NewGuid().ToString("N"));
    private ScratchpadStore Store => ScratchpadStore.InDataDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Write(string name, string text, DateTime? changed = null)
    {
        Directory.CreateDirectory(Store.Folder);
        var path = Path.Combine(Store.Folder, name);
        File.WriteAllText(path, text);
        if (changed is { } time) File.SetLastWriteTime(path, time);
        return path;
    }

    [Fact]
    public void TheFolderIsScratchpadsInTheDataFolder() =>
        Assert.Equal(Path.Combine(Path.GetFullPath(_root), "scratchpads"), Store.Folder);

    [Fact]
    public void TheFirstNameIsScratch1EvenBeforeTheFolderExists() => Assert.Equal("Scratch 1.cs", Store.NextName());

    [Fact]
    public void TheNextNameFillsTheLowestGap()
    {
        Write("Scratch 1.cs", "");
        Write("Scratch 3.cs", "");
        Assert.Equal("Scratch 2.cs", Store.NextName());
    }

    [Fact]
    public void NamesAreComparedWithoutCase()
    {
        Write("scratch 1.CS", "");
        Assert.Equal("Scratch 2.cs", Store.NextName());
    }

    [Fact]
    public void CreateWritesTheStartingProgramUnderTheNextName()
    {
        var first = Store.Create();
        var second = Store.Create();
        Assert.Equal("Scratch 1.cs", Path.GetFileName(first));
        Assert.Equal("Scratch 2.cs", Path.GetFileName(second));
        var text = File.ReadAllText(second);
        Assert.Contains("Scratch 2: run it with Ctrl+Alt+F5", text, StringComparison.Ordinal);
        Assert.Contains("static void Dump(object? value, string? label = null)", text, StringComparison.Ordinal);
        // Written without a byte order mark, so the first character is the comment.
        Assert.Equal((byte)'/', File.ReadAllBytes(second)[0]);
    }

    [Fact]
    public void CreateTakesTheContentItIsGiven()
    {
        var path = Store.Create(name => "// " + name);
        Assert.Equal("// Scratch 1", File.ReadAllText(path));
    }

    [Fact]
    public void TheListIsNewestFirstWithNameAndFirstCodeLine()
    {
        Write("Old.cs", "// note\nConsole.WriteLine(1);", new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Local));
        Write("New.cs", "#:package Humanizer@2.14.1\nusing Humanizer;\nvar x = 2;", new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Local));
        Write("Middle.cs", "", new DateTime(2026, 2, 1, 10, 0, 0, DateTimeKind.Local));
        Write("notes.txt", "not a scratchpad");

        var list = Store.List();

        Assert.Equal(["New.cs", "Middle.cs", "Old.cs"], list.Select(file => file.Name));
        Assert.Equal(["var x = 2;", "", "Console.WriteLine(1);"], list.Select(file => file.FirstCodeLine));
        Assert.Equal("New", list[0].DisplayName);
        Assert.Equal(new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Local), list[0].LastChanged);
    }

    [Fact]
    public void TheListIsEmptyWithoutAFolder() => Assert.Empty(Store.List());

    [Fact]
    public void FilesWithTheSameTimeAreListedByName()
    {
        var time = new DateTime(2026, 5, 5, 5, 5, 5, DateTimeKind.Local);
        Write("b.cs", "", time);
        Write("A.cs", "", time);
        Assert.Equal(["A.cs", "b.cs"], Store.List().Select(file => file.Name));
    }

    [Fact]
    public void RenameKeepsTheFileInTheFolderAndAddsTheExtension()
    {
        var path = Write("Scratch 1.cs", "var a = 1;");
        var renamed = Store.Rename(path, "  Dates and times  ");
        Assert.Equal(Path.Combine(Store.Folder, "Dates and times.cs"), renamed);
        Assert.False(File.Exists(path));
        Assert.Equal("var a = 1;", File.ReadAllText(renamed));
    }

    [Fact]
    public void RenameAcceptsNonAsciiNames()
    {
        var path = Write("Scratch 1.cs", "");
        var renamed = Store.Rename(path, "Zürich größe — 東京.cs");
        Assert.Equal("Zürich größe — 東京.cs", Path.GetFileName(renamed));
        Assert.True(File.Exists(renamed));
        Assert.Equal("Zürich größe — 東京", Assert.Single(Store.List()).DisplayName);
    }

    [Theory]
    [InlineData("../Escape")]
    [InlineData("..\\Escape")]
    [InlineData("sub/Name")]
    [InlineData("C:Name")]
    [InlineData("What?")]
    [InlineData("a|b")]
    [InlineData("<tag>")]
    [InlineData("quote\"")]
    [InlineData("star*")]
    public void RenameRefusesPathCharacters(string name)
    {
        var path = Write("Scratch 1.cs", "");
        var error = Assert.Throws<InvalidOperationException>(() => Store.Rename(path, name));
        Assert.Equal("A name cannot contain \\ / : * ? \" < > | or control characters.", error.Message);
        Assert.True(File.Exists(path));
        Assert.Equal(["Scratch 1.cs"], Directory.EnumerateFiles(Store.Folder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("", "Enter a name.")]
    [InlineData("   ", "Enter a name.")]
    [InlineData(".cs", "Enter a name.")]
    [InlineData("Name.", "A name cannot end with a dot or a space.")]
    [InlineData("..", "A name cannot end with a dot or a space.")]
    [InlineData("CON", "CON is a name Windows keeps for a device.")]
    [InlineData("lpt1.cs", "lpt1 is a name Windows keeps for a device.")]
    public void NamesWindowsCannotUseAreRefused(string name, string message) => Assert.Equal(message, ScratchpadStore.NameError(name));

    [Fact]
    public void ATooLongNameIsRefused()
    {
        Assert.Equal("Use at most 100 characters.", ScratchpadStore.NameError(new string('a', 101)));
        Assert.Null(ScratchpadStore.NameError(new string('a', 100)));
    }

    [Fact]
    public void RenameRefusesTheNameOfAnotherScratchpad()
    {
        var path = Write("Scratch 1.cs", "one");
        Write("Taken.cs", "two");
        var error = Assert.Throws<InvalidOperationException>(() => Store.Rename(path, "taken"));
        Assert.Equal("A scratchpad called taken already exists.", error.Message);
        Assert.Equal("two", File.ReadAllText(Path.Combine(Store.Folder, "Taken.cs")));
    }

    [Fact]
    public void RenameToTheSameNameChangesNothing()
    {
        var path = Write("Same.cs", "x");
        Assert.Equal(path, Store.Rename(path, "Same"));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void RenameOfAFileOutsideTheFolderIsRefused()
    {
        Directory.CreateDirectory(_root);
        var outside = Path.Combine(_root, "Outside.cs");
        File.WriteAllText(outside, "");
        Assert.Equal("That scratchpad no longer exists.", Assert.Throws<InvalidOperationException>(() => Store.Rename(outside, "Inside")).Message);
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void DeleteRemovesAScratchpadButNothingOutsideTheFolder()
    {
        var path = Write("Gone.cs", "");
        Store.Delete(path);
        Assert.False(File.Exists(path));

        var outside = Path.Combine(_root, "Keep.cs");
        File.WriteAllText(outside, "");
        Assert.Throws<InvalidOperationException>(() => Store.Delete(outside));
        Assert.Throws<InvalidOperationException>(() => Store.Delete(Path.Combine(Store.Folder, "..", "Keep.cs")));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void ContainsOnlyCSharpFilesDirectlyInTheFolder()
    {
        Assert.True(Store.Contains(Path.Combine(Store.Folder, "Scratch 9.cs")));
        Assert.True(Store.Contains(Path.Combine(Store.Folder, "sub", "..", "With space.CS")));
        Assert.False(Store.Contains(Path.Combine(Store.Folder, "sub", "Nested.cs")));
        Assert.False(Store.Contains(Path.Combine(Store.Folder, "notes.txt")));
        Assert.False(Store.Contains(Path.Combine(_root, "Scratch 1.cs")));
        Assert.False(Store.Contains(null));
        Assert.False(Store.Contains(""));
    }

    [Theory]
    [InlineData("#!/usr/bin/env dotnet\n#:package A@1.0.0\n\nusing System.Text;\n// note\nvar total = 3;", "var total = 3;")]
    [InlineData("/* a\n   block */\nConsole.WriteLine();", "Console.WriteLine();")]
    [InlineData("/* one line */ int x = 1;", "int x = 1;")]
    [InlineData("\uFEFF  // only comments\n\n", "")]
    [InlineData("using static System.Math; Console.WriteLine(Abs(-1));", "using static System.Math; Console.WriteLine(Abs(-1));")]
    [InlineData("Console.OutputEncoding = System.Text.Encoding.UTF8;\nDump(1);", "Dump(1);")]
    public void TheFirstCodeLineSkipsDirectivesCommentsAndUsings(string text, string expected) =>
        Assert.Equal(expected, ScratchpadStore.FirstCodeLine(text));

    [Fact]
    public void TheFirstCodeLineIsShortenedForTheList()
    {
        var line = ScratchpadStore.FirstCodeLine("var s = \"" + new string('x', 200) + "\";");
        Assert.Equal(120, line.Length);
        Assert.EndsWith("…", line, StringComparison.Ordinal);
    }

    [Fact]
    public void TheStartingProgramsFirstCodeLineIsItsCode() =>
        Assert.Equal("var numbers = Enumerable.Range(1, 5).ToArray();", ScratchpadStore.FirstCodeLine(ScratchpadTemplate.StartingProgram("Scratch 1")));

    [Fact]
    public void TheStartingProgramKeepsBracesOfTheNameOutOfTheInterpolation()
    {
        var text = ScratchpadTemplate.StartingProgram("Odd {name}");
        Assert.Contains("// Odd {name}: run it", text, StringComparison.Ordinal);
        Assert.Contains("$\"Hello from Odd {{name}}: the sum is {numbers.Sum()}\"", text, StringComparison.Ordinal);
    }
}
