using WpfStudio.Core.Scratchpad;

namespace WpfStudio.Core.Tests.Scratchpad;

/// <summary>The #: directives at the top of a scratchpad: read, insert, replace and remove, never touching the code.</summary>
public sealed class ScratchpadDirectivesTests
{
    [Fact]
    public void ReadsEveryKindOfDirectiveInTheHeader()
    {
        var text = "#!/usr/bin/env dotnet\n#:sdk Microsoft.NET.Sdk.Web\n#:package Humanizer.Core@2.14.1\n// a note\n\n#:property LangVersion = preview\n#:project ../Lib/Lib.csproj\n#:unknown thing\nConsole.WriteLine();\n#:package Late@1.0.0\n";
        var directives = ScratchpadDirectives.Read(text);
        Assert.Equal(
            [
                (ScratchpadDirectiveKind.Sdk, "Microsoft.NET.Sdk.Web", "", 1),
                (ScratchpadDirectiveKind.Package, "Humanizer.Core", "2.14.1", 2),
                (ScratchpadDirectiveKind.Property, "LangVersion", "preview", 5),
                (ScratchpadDirectiveKind.Project, "../Lib/Lib.csproj", "", 6),
                (ScratchpadDirectiveKind.Other, "unknown", "thing", 7),
            ],
            directives.Select(directive => (directive.Kind, directive.Name, directive.Value, directive.Line)));
    }

    [Fact]
    public void APackageWithoutAVersionHasAnEmptyVersion() =>
        Assert.Equal(("Newtonsoft.Json", ""), ScratchpadDirectives.Read("#:package Newtonsoft.Json\n").Select(d => (d.Name, d.Value)).Single());

    [Fact]
    public void AddingTheFirstDirectiveGoesAtTheTopWithABlankLineBeforeTheCode() =>
        Assert.Equal("#:package A@1.0.0\n\nConsole.WriteLine();\n", ScratchpadDirectives.SetPackage("Console.WriteLine();\n", "A", "1.0.0"));

    [Fact]
    public void AddingTheFirstDirectiveDoesNotDoubleABlankLine() =>
        Assert.Equal("#:package A@1.0.0\n\nvar x = 1;", ScratchpadDirectives.SetPackage("\nvar x = 1;", "A", "1.0.0"));

    // A text without any line break gets the system's own.
    private static readonly string NL = Environment.NewLine;

    [Fact]
    public void AddingToAnEmptyFileGivesOneLine() =>
        Assert.Equal("#:package A@1.0.0" + NL, ScratchpadDirectives.SetPackage("", "A", "1.0.0"));

    [Fact]
    public void ANewDirectiveGoesUnderTheLastExistingOne()
    {
        var text = "// notes\n#:property PublishAot=false\n\n// more\n#:package A@1.0.0\n\nvar x = 1;\n";
        Assert.Equal("// notes\n#:property PublishAot=false\n\n// more\n#:package A@1.0.0\n#:package B@2.0.0\n\nvar x = 1;\n", ScratchpadDirectives.SetPackage(text, "B", "2.0.0"));
    }

    [Fact]
    public void TheShebangLineStaysFirst()
    {
        Assert.Equal("#!/usr/bin/env dotnet\n#:package A@1.0.0\n\nvar x = 1;\n", ScratchpadDirectives.SetPackage("#!/usr/bin/env dotnet\nvar x = 1;\n", "A", "1.0.0"));
        Assert.Equal("#!/usr/bin/env dotnet\n#:package A@1.0.0\n#:project ../P.csproj\nvar x = 1;\n", ScratchpadDirectives.AddProject("#!/usr/bin/env dotnet\n#:package A@1.0.0\nvar x = 1;\n", "../P.csproj"));
    }

    [Fact]
    public void SettingAPackageAgainReplacesItsVersionInPlace()
    {
        var text = "#:package humanizer.core@2.0.0\n#:package Other@1.0.0\nvar x = 1;\n";
        Assert.Equal("#:package Humanizer.Core@2.14.1\n#:package Other@1.0.0\nvar x = 1;\n", ScratchpadDirectives.SetPackage(text, "Humanizer.Core", "2.14.1"));
    }

    [Fact]
    public void DuplicateLinesForThePackageCollapseIntoOne() =>
        Assert.Equal("#:package A@3.0.0\n#:package B@1.0.0\nx();\n", ScratchpadDirectives.SetPackage("#:package A@1.0.0\n#:package B@1.0.0\n#:package A@2.0.0\nx();\n", "A", "3.0.0"));

    [Fact]
    public void APackageWithoutVersionIsWrittenWithoutAt() =>
        Assert.Equal("#:package A" + NL + NL + "x();", ScratchpadDirectives.SetPackage("x();", "A", null));

    [Fact]
    public void CrLfFilesGetCrLfLinesAndKeepTheirOtherLines()
    {
        var text = "#:package A@1.0.0\r\n\r\nvar x = 1;\r\nvar y = 2;\r\n";
        Assert.Equal("#:package A@1.0.0\r\n#:property Nullable=enable\r\n\r\nvar x = 1;\r\nvar y = 2;\r\n", ScratchpadDirectives.SetProperty(text, "Nullable", "enable"));
        Assert.Equal("#:property Nullable=enable\r\n\r\nvar x = 1;\r\n", ScratchpadDirectives.SetProperty("var x = 1;\r\n", "Nullable", "enable"));
    }

    [Fact]
    public void MixedLineEndingsInTheCodeAreLeftAlone()
    {
        var code = "var x = 1;\r\nvar y = 2;\nvar z = 3;\r\n";
        var result = ScratchpadDirectives.SetPackage("#:package A@1.0.0\n" + code, "B", "1.0.0");
        Assert.EndsWith(code, result, StringComparison.Ordinal);
        Assert.Equal(code, ScratchpadDirectives.RemovePackage("#:package A@1.0.0\n" + code, "A"));
    }

    [Fact]
    public void AByteOrderMarkStaysAtTheStart()
    {
        Assert.Equal("\uFEFF#:package A@1.0.0\n\nvar x = 1;\n", ScratchpadDirectives.SetPackage("\uFEFFvar x = 1;\n", "A", "1.0.0"));
        Assert.Equal("\uFEFF#!/usr/bin/env dotnet\n#:package A@1.0.0\n\nx();", ScratchpadDirectives.SetPackage("\uFEFF#!/usr/bin/env dotnet\nx();", "A", "1.0.0"));
        Assert.Equal("\uFEFFx();", ScratchpadDirectives.RemovePackage("\uFEFF#:package A@1.0.0\n\nx();", "A"));
    }

    [Fact]
    public void ALastDirectiveWithoutNewlineGetsOneBeforeTheNextLine() =>
        Assert.Equal("#:package A@1.0.0" + NL + "#:package B@1.0.0" + NL, ScratchpadDirectives.SetPackage("#:package A@1.0.0", "B", "1.0.0"));

    [Fact]
    public void DirectivesBelowTheCodeAreNeitherReadNorChanged()
    {
        var text = "var x = 1;\n#:package A@1.0.0\n";
        Assert.Empty(ScratchpadDirectives.Read(text));
        Assert.Equal(text, ScratchpadDirectives.RemovePackage(text, "A"));
        Assert.Equal("#:package A@2.0.0\n\nvar x = 1;\n#:package A@1.0.0\n", ScratchpadDirectives.SetPackage(text, "A", "2.0.0"));
    }

    [Fact]
    public void CodeThatLooksLikeADirectiveInAStringIsNotTouched()
    {
        var text = "#:package A@1.0.0\n\nConsole.WriteLine(\"#:package A@1.0.0\");\n";
        Assert.Equal("\nConsole.WriteLine(\"#:package A@1.0.0\");\n".TrimStart('\n'), ScratchpadDirectives.RemovePackage(text, "A"));
    }

    [Fact]
    public void RemovingTheLastDirectiveTakesItsBlankLineToo() =>
        Assert.Equal("var x = 1;\n", ScratchpadDirectives.RemoveProject("#:project ../Lib/Lib.csproj\n\nvar x = 1;\n", "../Lib/Lib.csproj"));

    [Fact]
    public void RemovingOneOfSeveralDirectivesKeepsTheRestAndTheBlankLine() =>
        Assert.Equal("#:package A@1.0.0\n\nvar x = 1;\n", ScratchpadDirectives.RemoveProject("#:package A@1.0.0\n#:project ../Lib/Lib.csproj\n\nvar x = 1;\n", "../Lib/Lib.csproj"));

    [Fact]
    public void RemovingWhatIsNotThereReturnsTheSameText()
    {
        const string text = "#:package A@1.0.0\nx();";
        Assert.Same(text, ScratchpadDirectives.RemoveProperty(text, "Nullable"));
    }

    [Fact]
    public void AProjectIsFoundWithEitherSeparator()
    {
        var text = "#:project ..\\Lib\\Lib.csproj\nx();";
        Assert.True(ScratchpadDirectives.HasProject(text, "../Lib/Lib.csproj"));
        Assert.Same(text, ScratchpadDirectives.AddProject(text, "../Lib/Lib.csproj"));
        Assert.Equal("x();", ScratchpadDirectives.RemoveProject(text, "../Lib/Lib.csproj"));
    }

    [Fact]
    public void AProjectPathWithSpacesIsKeptWhole()
    {
        var text = ScratchpadDirectives.AddProject("x();", "../My Lib/My Lib.csproj");
        Assert.Equal("#:project ../My Lib/My Lib.csproj" + NL + NL + "x();", text);
        Assert.Equal("../My Lib/My Lib.csproj", ScratchpadDirectives.Read(text).Single().Name);
    }

    [Fact]
    public void PropertiesAreReadAndReplacedByName()
    {
        var text = "#:property TargetFramework=net8.0-windows\nx();";
        Assert.Equal("net8.0-windows", ScratchpadDirectives.Property(text, "targetframework"));
        Assert.Equal("#:property TargetFramework=net10.0-windows\nx();", ScratchpadDirectives.SetProperty(text, "TargetFramework", "net10.0-windows"));
        Assert.Null(ScratchpadDirectives.Property(text, "Nullable"));
    }

    [Fact]
    public void TheStartingProgramTakesAPackageUnderItsProperty()
    {
        var text = ScratchpadTemplate.StartingProgram("Scratch 1");
        var result = ScratchpadDirectives.SetPackage(text, "Humanizer.Core", "2.14.1");
        var newline = Environment.NewLine;
        Assert.Contains("#:property PublishAot=false" + newline + "#:package Humanizer.Core@2.14.1" + newline + newline, result, StringComparison.Ordinal);
        Assert.Equal(text.Length + "#:package Humanizer.Core@2.14.1".Length + newline.Length, result.Length);
    }
}
