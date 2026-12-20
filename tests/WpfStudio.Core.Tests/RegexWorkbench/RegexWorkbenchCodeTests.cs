using System.Text.RegularExpressions;
using WpfStudio.Core.Text.RegexWorkbench;

namespace WpfStudio.Core.Tests.RegexWorkbench;

/// <summary>
/// The C# side of the workbench: the literal reader at a caret, the code writer and its choice of string form (checked by
/// reading what it wrote back with the reader, without compiling), the option rules, and what is remembered per workspace.
/// </summary>
public sealed class RegexWorkbenchCodeTests
{
    private static RegexWorkbenchLiteral At(string code, string marker = "|")
    {
        var offset = code.IndexOf(marker, StringComparison.Ordinal);
        var text = code.Remove(offset, marker.Length);
        var literal = RegexWorkbenchCSharpLiteral.ReadAt(text, offset, out var problem);
        Assert.True(literal is not null, problem);
        return literal;
    }

    // ------------------------------------------------------------------ Reading a literal at the caret

    [Fact]
    public void ARegularLiteralIsUnescaped()
    {
        var literal = At("var ok = Regex.IsMatch(input, \"^\\\\d{3}\\t|\\\"x\\u0041\\\"$\");");
        Assert.Equal("^\\d{3}\t\"xA\"$", literal.Pattern);
        Assert.Equal(RegexOptions.None, literal.Options);
    }

    [Fact]
    public void AVerbatimLiteralAndTheOptionsOfItsCall()
    {
        var literal = At("private static readonly Regex Year = new(@\"(?<y>\\d{4})\"\"|\", RegexOptions.IgnoreCase | RegexOptions.Multiline, TimeSpan.FromSeconds(2));");
        Assert.Equal("(?<y>\\d{4})\"", literal.Pattern);
        Assert.Equal(RegexOptions.IgnoreCase | RegexOptions.Multiline, literal.Options);
    }

    [Fact]
    public void TheGeneratedRegexAttributeWithOptionsOnTheNextLineAndACompiledFlagDropped()
    {
        var literal = At("[GeneratedRegex(@\"\\b\\w+|\\b\",\n    RegexOptions.ExplicitCapture | RegexOptions.Compiled /* , RegexOptions.IgnoreCase */)]\nprivate static partial Regex Words();\nvoid M() { Regex.IsMatch(\"\", \"x\", RegexOptions.Singleline); }");
        Assert.Equal("\\b\\w+\\b", literal.Pattern);
        Assert.Equal(RegexOptions.ExplicitCapture, literal.Options);
    }

    [Fact]
    public void RawLiteralsOnOneLineAndOnSeveral()
    {
        Assert.Equal("say \"hi\" now", At("var r = new Regex(\"\"\"say \"|hi\" now\"\"\");").Pattern);
        var multiLine = At("        var r = new Regex(\"\"\"\n            ^ \\d+   # digits|\n              (?<x> a )\n            \"\"\", RegexOptions.IgnorePatternWhitespace);");
        Assert.Equal("^ \\d+   # digits\n  (?<x> a )", multiLine.Pattern);
        Assert.Equal(RegexOptions.IgnorePatternWhitespace, multiLine.Options);
        Assert.Equal("a\r\nb", At("var r = \"\"\"\r\n    a|\r\n    b\r\n    \"\"\";").Pattern);
    }

    [Fact]
    public void QuotesInCommentsCharactersAndOtherStringsDoNotConfuseTheReader()
    {
        var literal = At("// a \"quote\" in a comment\nvar c = '\"'; /* \" */ var s = $\"{(x ? \"a\" : \"b\")}\" + @\"c:\\\"; var r = \"wh|ere\";");
        Assert.Equal("where", literal.Pattern);
    }

    [Fact]
    public void TheCaretOutsideALiteralOrInAnInterpolatedOneIsRefusedWithAReason()
    {
        Assert.Null(RegexWorkbenchCSharpLiteral.ReadAt("var r = new Regex(\"a\");", 4, out var problem));
        Assert.Equal("The caret is not in a string literal. Put it inside the pattern's quotes and try again.", problem);
        Assert.Null(RegexWorkbenchCSharpLiteral.ReadAt("var s = $\"a{b}c\";", 11, out problem));
        Assert.StartsWith("The caret is in an interpolated string.", problem, StringComparison.Ordinal);
        Assert.Null(RegexWorkbenchCSharpLiteral.ReadAt("// \"not a string\"", 6, out problem));
        Assert.StartsWith("The caret is not in a string literal.", problem, StringComparison.Ordinal);
        Assert.Null(RegexWorkbenchCSharpLiteral.ReadAt("var s = \"open\nvar t = 1;", 10, out problem));
        Assert.Equal("The string literal at the caret is not closed.", problem);
        // Just after the closing quote still counts as in the literal.
        Assert.Equal("ab", RegexWorkbenchCSharpLiteral.ReadAt("x(\"ab\")", 6, out _)!.Pattern);
    }

    // ------------------------------------------------------------------ Writing code

    [Theory]
    [InlineData("abc", "\"abc\"")]
    [InlineData(@"\d+", "@\"\\d+\"")]
    [InlineData("say \"hi\" now", "\"\"\"say \"hi\" now\"\"\"")]
    [InlineData("a\"\"\"b", "\"\"\"\"a\"\"\"b\"\"\"\"")]
    [InlineData("\"quoted\"", "\"\"\"\n\"quoted\"\n\"\"\"")]
    [InlineData("a\n b", "\"\"\"\na\n b\n\"\"\"")]
    [InlineData("tab\there", "\"tab\\there\"")]
    [InlineData("cr\r\nlf\\", "\"cr\\r\\nlf\\\\\"")]
    public void TheLiteralNeedsTheLeastEscaping(string pattern, string expected) =>
        Assert.Equal(expected, RegexWorkbenchCodeWriter.Literal(pattern));

    [Theory]
    [InlineData("abc")]
    [InlineData(@"^(?<year>\d{4})-(?<month>\d\d)$")]
    [InlineData("say \"hi\" \\d")]
    [InlineData("\"")]
    [InlineData("\"\"\"\"")]
    [InlineData("a\"\"\"\"b")]
    [InlineData("x\n  # comment\n  y+")]
    [InlineData("\n")]
    [InlineData("tab\t\u0001\0end\\")]
    [InlineData("é \\u0041 {x}")]
    [InlineData("")]
    public void WhatTheWriterWritesReadsBackAsThePattern(string pattern)
    {
        var literal = RegexWorkbenchCodeWriter.Literal(pattern);
        Assert.Equal(pattern, RegexWorkbenchCSharpLiteral.Read(literal));
        foreach (var form in Enum.GetValues<RegexWorkbenchCodeForm>())
        {
            var code = RegexWorkbenchCodeWriter.Write(form, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline, TimeSpan.FromSeconds(2));
            // Indented as an insertion at a caret four spaces in would indent it.
            var indented = "    " + RegexWorkbenchCodeWriter.Indent(code, "    ", "\n");
            var offset = indented.IndexOf(literal.Split('\n')[0], StringComparison.Ordinal) + Math.Min(literal.Length, literal.Split('\n')[0].Length);
            var read = RegexWorkbenchCSharpLiteral.ReadAt(indented, offset, out var problem);
            Assert.True(read is not null, $"{form}: {problem}\n{indented}");
            Assert.Equal(pattern, read.Pattern);
            Assert.Equal(RegexOptions.IgnoreCase | RegexOptions.Multiline, read.Options);
        }
    }

    [Fact]
    public void EachFormOfCode()
    {
        Assert.Equal("[GeneratedRegex(@\"\\d{4}\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]\nprivate static partial Regex YearNumber();",
            RegexWorkbenchCodeWriter.Write(RegexWorkbenchCodeForm.GeneratedRegex, @"\d{4}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2), "year number"));
        Assert.Equal("[GeneratedRegex(\"abc\")]\nprivate static partial Regex MyPattern();",
            RegexWorkbenchCodeWriter.Write(RegexWorkbenchCodeForm.GeneratedRegex, "abc", RegexOptions.None, TimeSpan.FromSeconds(2)));
        Assert.Equal("private static readonly Regex MyPattern = new(\"abc\", RegexOptions.None, TimeSpan.FromMilliseconds(500));",
            RegexWorkbenchCodeWriter.Write(RegexWorkbenchCodeForm.Field, "abc", RegexOptions.None, TimeSpan.FromMilliseconds(500)));
        Assert.Equal("Regex.IsMatch(input, \"abc\", RegexOptions.Singleline, TimeSpan.FromSeconds(10))",
            RegexWorkbenchCodeWriter.Write(RegexWorkbenchCodeForm.IsMatch, "abc", RegexOptions.Singleline, TimeSpan.FromSeconds(10)));
        Assert.Equal("_2fa", RegexWorkbenchCodeWriter.Identifier("2fa"));
    }

    [Fact]
    public void TheUsingDirectiveGoesAfterTheFilesUsingsOnceOnly()
    {
        const string file = "// header\r\nusing System;\r\nusing IO = System.IO;\r\n\r\nnamespace A;\r\nusing (var x = y) { }";
        var (offset, text) = RegexWorkbenchCodeWriter.UsingInsertion(file, "\r\n")!.Value;
        Assert.Equal(file.IndexOf("\r\n\r\nnamespace", StringComparison.Ordinal) + 2, offset);
        Assert.Equal("using System.Text.RegularExpressions;\r\n", text);
        Assert.Equal((0, "using System.Text.RegularExpressions;\n\n"), RegexWorkbenchCodeWriter.UsingInsertion("namespace A;\nclass B { }", "\n"));
        Assert.Equal((13, "\nusing System.Text.RegularExpressions;"), RegexWorkbenchCodeWriter.UsingInsertion("using System;", "\n"));
        Assert.Null(RegexWorkbenchCodeWriter.UsingInsertion("global using System.Text.RegularExpressions;\n", "\n"));
    }

    // ------------------------------------------------------------------ Option rules

    [Fact]
    public void EcmaScriptDisablesTheOptionsItCannotCombineWith()
    {
        var states = RegexWorkbenchOptionRules.Evaluate(RegexOptions.ECMAScript | RegexOptions.Singleline, "a");
        string? Reason(RegexOptions flag) => states.Single(state => state.Option.Flag == flag).DisabledReason;
        Assert.Null(Reason(RegexOptions.IgnoreCase));
        Assert.Null(Reason(RegexOptions.Multiline));
        Assert.Null(Reason(RegexOptions.CultureInvariant));
        Assert.Null(Reason(RegexOptions.ECMAScript));
        foreach (var flag in new[] { RegexOptions.Singleline, RegexOptions.ExplicitCapture, RegexOptions.IgnorePatternWhitespace, RegexOptions.RightToLeft, RegexOptions.NonBacktracking })
            Assert.Equal("ECMAScript can only be combined with IgnoreCase, Multiline and CultureInvariant.", Reason(flag));
        // The choice is kept, but only what the engine accepts applies.
        var effective = RegexWorkbenchOptionRules.Effective(RegexOptions.ECMAScript | RegexOptions.Singleline | RegexOptions.IgnoreCase, "a");
        Assert.Equal(RegexOptions.ECMAScript | RegexOptions.IgnoreCase, effective);
        Assert.Null(RegexWorkbenchEvaluator.Validate("a", effective));
        Assert.NotNull(RegexWorkbenchEvaluator.Validate("a", RegexOptions.ECMAScript | RegexOptions.Singleline));
    }

    [Fact]
    public void NonBacktrackingIsDisabledWithTheEnginesReasonForConstructsItRefuses()
    {
        var reason = RegexWorkbenchOptionRules.ReasonDisabled(RegexOptions.NonBacktracking, RegexOptions.None, @"(a)\1");
        Assert.NotNull(reason);
        Assert.Contains("NonBacktracking", reason, StringComparison.Ordinal);
        Assert.Contains("backreference", reason, StringComparison.Ordinal);
        Assert.NotNull(RegexWorkbenchOptionRules.ReasonDisabled(RegexOptions.NonBacktracking, RegexOptions.None, "(?=a)"));
        Assert.Null(RegexWorkbenchOptionRules.ReasonDisabled(RegexOptions.NonBacktracking, RegexOptions.None, @"\d+"));
        // An invalid pattern is the pattern's problem, not NonBacktracking's.
        Assert.Null(RegexWorkbenchOptionRules.ReasonDisabled(RegexOptions.NonBacktracking, RegexOptions.None, "(a"));
        Assert.Equal("NonBacktracking cannot search right to left.", RegexWorkbenchOptionRules.ReasonDisabled(RegexOptions.NonBacktracking, RegexOptions.RightToLeft, "a"));
        Assert.Null(RegexWorkbenchOptionRules.ReasonDisabled(RegexOptions.RightToLeft, RegexOptions.NonBacktracking, "a"));
        Assert.Equal(RegexOptions.RightToLeft, RegexWorkbenchOptionRules.Effective(RegexOptions.RightToLeft | RegexOptions.NonBacktracking, "a"));
        Assert.Equal(RegexOptions.IgnoreCase, RegexWorkbenchOptionRules.Effective(RegexOptions.IgnoreCase | RegexOptions.NonBacktracking, @"(a)\1"));
    }

    [Fact]
    public void EveryOptionHasANoteAndEveryCombinationTheRulesAllowIsAcceptedByTheEngine()
    {
        Assert.Equal(9, RegexWorkbenchOptionRules.All.Count);
        Assert.All(RegexWorkbenchOptionRules.All, option => Assert.False(string.IsNullOrWhiteSpace(option.Note)));
        for (var mask = 0; mask < 1 << RegexWorkbenchOptionRules.All.Count; mask++)
        {
            var chosen = RegexWorkbenchOptionRules.All.Where((_, index) => (mask & (1 << index)) != 0).Aggregate(RegexOptions.None, (flags, option) => flags | option.Flag);
            var effective = RegexWorkbenchOptionRules.Effective(chosen, "a+b");
            Assert.True(RegexWorkbenchEvaluator.Validate("a+b", effective) is null, effective.ToString());
        }
    }

    // ------------------------------------------------------------------ Remembered per workspace

    [Fact]
    public void SavedExpressionsAreReplacedByNameKeptInOrderAndLimitedToTwenty()
    {
        var list = RegexWorkbenchMemory.Save([], new("Year", @"\d{4}", RegexOptions.None), out var problem)!;
        Assert.Null(problem);
        list = RegexWorkbenchMemory.Save(list, new(" email ", "@", RegexOptions.IgnoreCase), out _)!;
        list = RegexWorkbenchMemory.Save(list, new("year", @"\d{2}", RegexOptions.None), out _)!;
        Assert.Equal(["email", "year"], list.Select(item => item.Name));
        Assert.Equal(@"\d{2}", list[1].Pattern);
        Assert.Null(RegexWorkbenchMemory.Save(list, new("  ", "x", RegexOptions.None), out problem));
        Assert.Equal("Type a name for the expression first.", problem);
        for (var i = 0; list.Count < RegexWorkbenchMemory.MaxSaved; i++) list = RegexWorkbenchMemory.Save(list, new($"p{i:00}", "x", RegexOptions.None), out _)!;
        Assert.Null(RegexWorkbenchMemory.Save(list, new("one more", "x", RegexOptions.None), out problem));
        Assert.Equal("Up to 20 expressions can be saved in a workspace. Delete one first.", problem);
        // Replacing one by name is still allowed when the list is full.
        Assert.NotNull(RegexWorkbenchMemory.Save(list, new("EMAIL", "x", RegexOptions.None), out _));
        Assert.Equal(19, RegexWorkbenchMemory.Delete(list, "Email").Count);
    }

    [Fact]
    public async Task TheWorkspaceStateStoreKeepsTheLastPatternAndAtMost64KBOfSample()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio-RegexWorkbench-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WorkspaceStateStore<RegexWorkbenchMemory>("regex-workbench", directory);
            var workspace = Path.Combine(directory, "My Solution.sln");
            var memory = new RegexWorkbenchMemory(@"(?<y>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled, new string('s', 70_000), "$1", 0.5,
                [new("Year", @"\d{4}", RegexOptions.Multiline, "x")]);
            await store.SaveAsync(workspace, [memory.ForStorage()]);
            var loaded = Assert.Single(await store.LoadAsync(workspace));
            Assert.Equal(@"(?<y>\d+)", loaded.Pattern);
            Assert.Equal(RegexOptions.IgnoreCase, loaded.Options);
            Assert.Equal(RegexWorkbenchMemory.MaxRememberedSample, loaded.Sample.Length);
            Assert.Equal(0.5, loaded.TimeoutSeconds);
            Assert.Equal(("Year", @"\d{4}", RegexOptions.Multiline, "x"), (loaded.Saved[0].Name, loaded.Saved[0].Pattern, loaded.Saved[0].Options, loaded.Saved[0].Replacement));
            Assert.Empty(await store.LoadAsync(Path.Combine(directory, "Other.sln")));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TheSampleIsNotCutBetweenTheHalvesOfACharacter()
    {
        var sample = new string('a', RegexWorkbenchMemory.MaxRememberedSample - 1) + "😀" + "tail";
        var stored = (RegexWorkbenchMemory.Empty with { Sample = sample }).ForStorage();
        Assert.Equal(RegexWorkbenchMemory.MaxRememberedSample - 1, stored.Sample.Length);
    }

    [Theory]
    [InlineData("x\n  # comment\n  y+")]
    [InlineData("\"quoted\"\nline")]
    public void APatternWithALineBreakInsertedIntoACrlfFileKeepsItsLineFeed(string pattern)
    {
        foreach (var form in Enum.GetValues<RegexWorkbenchCodeForm>())
        {
            var code = RegexWorkbenchCodeWriter.Write(form, pattern, RegexOptions.IgnorePatternWhitespace, TimeSpan.FromSeconds(2), newline: "\r\n");
            var file = "class C\r\n{\r\n    " + RegexWorkbenchCodeWriter.Indent(code, "    ", "\r\n") + "\r\n}\r\n";
            // A line break inside a raw or verbatim string is the file's line break, so none may be left inside the literal.
            var open = file.IndexOf('"', StringComparison.Ordinal);
            var read = RegexWorkbenchCSharpLiteral.ReadAt(file, open + 1, out var problem);
            Assert.True(read is not null, $"{form}: {problem}\n{file}");
            Assert.Equal(pattern, read.Pattern);
        }
        // For a file with \n line endings the readable multi-line raw string is still used.
        Assert.Contains("\"\"\"\n", RegexWorkbenchCodeWriter.Write(RegexWorkbenchCodeForm.Field, pattern, RegexOptions.None, TimeSpan.FromSeconds(2)), StringComparison.Ordinal);
    }
}
