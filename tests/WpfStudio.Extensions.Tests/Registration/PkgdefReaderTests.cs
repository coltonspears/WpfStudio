using System.Text;
using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Tests.Registration;

public sealed class PkgdefReaderTests
{
    [Theory]
    [InlineData("\"a\"=\"C:\\\\x\\\\y\"", "C:\\x\\y")]
    [InlineData("\"a\"=\"C:\\x\\y\"", "C:\\x\\y")]
    [InlineData("\"a\"=\"say \\\"hi\\\" now\"", "say \"hi\" now")]
    [InlineData("\"a\"=\"$PackageFolder$\\\"", "$PackageFolder$\\")]
    [InlineData("  \"a\" = \"spaced\"  ", "spaced")]
    public void ReadTextKeepsBackslashesAndQuotes(string line, string expected) => Assert.Equal(expected, Single(line).Text("a"));

    [Theory]
    [InlineData("\"a\"=dword:0000000a", 10)]
    [InlineData("\"a\"=dword:ffffffff", 4294967295)]
    [InlineData("\"a\"=qword:0000000000000010", 16)]
    public void ReadNumberIsHexadecimal(string line, long expected) => Assert.Equal(expected, Single(line).Number("a"));

    [Fact]
    public void ReadBytesGoesOverSeveralLines() => Assert.Equal([1, 2, 255, 4], Single("\"a\"=hex:01,02,\\\r\n  ff,04").Values.Single().Bytes);

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    public void ReadFileWithByteOrderMark(string encoding)
    {
        var chosen = Encoding.GetEncoding(encoding);
        byte[] file = [.. chosen.GetPreamble(), .. chosen.GetBytes("[$RootKey$\\Key]\r\n\"a\"=\"ü\"")];

        Assert.Equal("ü", Assert.Single(PkgdefReader.Read(file)).Text("a"));
    }

    [Fact]
    public void ReadCommentsAndNonsenseAreLeftOut()
    {
        var section = Assert.Single(PkgdefReader.Read("; note\n// note\n\"lost\"=\"x\"\n[$RootKey$\\Key\\Sub]\nnonsense\n\"open=\n@=\"default\""));

        Assert.Equal(["Key", "Sub"], section.Parts);
        Assert.Equal("default", section.Default);
        Assert.Single(section.Values);
    }

    private static PkgdefSection Single(string line) => Assert.Single(PkgdefReader.Read("[$RootKey$\\Key]\r\n" + line));
}
