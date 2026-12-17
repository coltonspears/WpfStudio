using WpfStudio.Core.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// A save never changes a character inside a C# literal, whatever the .editorconfig or the editor settings ask for. The
/// rules below are those of a repository with trim_trailing_whitespace = true and insert_final_newline = true; plain saves
/// never convert line breaks, Code cleanup converts them to end_of_line outside literals and comments.
/// </summary>
public sealed class SaveTextProtectionTests
{
    private static readonly SaveWhitespaceRules Save = new(true, true, null, "\n");
    private static readonly SaveWhitespaceRules Cleanup = new(true, true, "\n", "\n");

    private static string Tidy(string path, string text, SaveWhitespaceRules rules) =>
        WhitespaceCleanup.Apply(text, SaveWhitespace.Edits(text, rules, SaveTextProtection.Read(path, text, CSharpProtectedText.Ranges)));

    [Fact]
    public void VerbatimLiteralsKeepTrailingSpacesTabsAndCrlfInAnLfRepository()
    {
        const string text = "class C\r\n{   \r\n    string s = @\"line one   \r\nline two\t\r\n\";  \r\n}\r\n";
        Assert.Equal("class C\r\n{\r\n    string s = @\"line one   \r\nline two\t\r\n\";\r\n}\r\n", Tidy("C.cs", text, Save));
        // Cleanup converts the code's line breaks and still leaves the literal's alone.
        Assert.Equal("class C\n{\n    string s = @\"line one   \r\nline two\t\r\n\";\n}\n", Tidy("C.cs", text, Cleanup));
    }

    [Fact]
    public void RawAndInterpolatedRawLiteralsKeepEveryCharacter()
    {
        const string text = "class C\n{\n    string a = \"\"\"\n        x   \n        y\t\n        \"\"\";   \n"
            + "    string b = $$\"\"\"\n        {{a}}  \n        {  \n        \"\"\";\n"
            + "    string c = $@\"{a}   \r\n\";\n    byte[] d = \"\"\"\n        u8  \n        \"\"\"u8;\n}";
        string expected = text.Replace("\"\"\";   \n", "\"\"\";\n", StringComparison.Ordinal) + "\n";
        Assert.Equal(expected, Tidy("C.cs", text, Save));
    }

    [Fact]
    public void CommentsLoseTrailingSpacesButMultiLineLiteralsDoNot()
    {
        const string text = "// note   \n/* block   \r\n   more  */\nclass C { string s = @\"keep   \n\"; } /// <summary>x  </summary>\n";
        Assert.Equal("// note\n/* block\r\n   more  */\nclass C { string s = @\"keep   \n\"; } /// <summary>x  </summary>\n", Tidy("C.cs", text, Save));
        // The block comment's own line break is not converted either.
        Assert.Contains("/* block\r\n", Tidy("C.cs", text, Cleanup), StringComparison.Ordinal);
    }

    [Fact]
    public void ALiteralEndingAtTheLineEndAndDisabledCodeAreKept()
    {
        const string text = "class C\n{\n    string s = \"a  \";   \n#if NEVER\n    string t = @\"b   \n\";   \n#endif\n}\n";
        Assert.Equal("class C\n{\n    string s = \"a  \";\n#if NEVER\n    string t = @\"b   \n\";   \n#endif\n}\n", Tidy("C.cs", text, Save));
    }

    [Fact]
    public void SyntaxErrorsMeanNothingIsTrimmedAndTheEndIsKept()
    {
        const string text = "class C { string s = @\"open   \n  ";
        var protection = SaveTextProtection.Read("C.cs", text, CSharpProtectedText.Ranges);
        Assert.Null(protection.Spans);
        Assert.Contains("syntax errors", protection.Unknown, StringComparison.Ordinal);
        Assert.Equal(text, Tidy("C.cs", text, Save));
    }

    [Fact]
    public void FileTypesWithoutAReaderAreNotTrimmedButXamlAndPlainTextAre()
    {
        Assert.Equal("$a = @\"\nx  \n\"@\n", Tidy("Script.ps1", "$a = @\"\nx  \n\"@", Save));
        Assert.Contains(".ps1 files", SaveTextProtection.Read("Script.ps1", "", CSharpProtectedText.Ranges).Unknown, StringComparison.Ordinal);
        Assert.Equal("a\nb\n", Tidy("Notes.txt", "a  \nb\t", Save));
        Assert.Equal("<Grid Tag=\"a  \n\" />\n", Tidy("View.xaml", "<Grid Tag=\"a  \n\" />  ", Save));
    }
}
