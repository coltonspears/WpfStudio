using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace.Tests;

public sealed class TypedFormattingTests
{
    // '|' is the caret, right behind what was typed. Spacing after it and in other statements is odd on purpose: it stays.
    [Theory]
    [InlineData("class A { void Run() { int a=1 ;| int b=2 ; } }", "class A { void Run() { int a = 1;| int b=2 ; } }")]
    [InlineData("class A\n{\n    void Run()\n    {\n        int b=2;\n    if(b>1)\n            Run( );|\n    }\n}\n", "class A\n{\n    void Run()\n    {\n        int b=2;\n        if (b > 1)\n            Run();|\n    }\n}\n")]
    [InlineData("class A\n{\n    void Run()\n    {\n        if(true){\n        Run( );\n        }|\n        int b=2;\n    }\n}\n", "class A\n{\n    void Run()\n    {\n        if (true)\n        {\n            Run();\n        }|\n        int b=2;\n    }\n}\n")]
    [InlineData("class A { void Run() { int a=1;|b } }", "class A { void Run() { int a = 1;|b } }")]
    [InlineData("class A\n{\n    int Total{get;set;}|\n}\n", "class A\n{\n    int Total { get; set; }|\n}\n")]
    [InlineData("using  System ;|\nclass A{ }\n", "using System;|\nclass A{ }\n")]
    // Only the brace of a type is put in its place, not the type laid out again.
    [InlineData("class A\n{\n    int a=1;\n    }|\n", "class A\n{\n    int a=1;\n}|\n")]
    public async Task WhatIsCompletedIsFormattedAndNothingElse(string typed, string formatted)
    {
        Assert.Equal(formatted, await FormatAsync(typed));
    }

    [Theory]
    [InlineData("class A { void Run() { for (int i=0;| i<3; i++) { } } }")]
    [InlineData("class A { void Run() { var  a = \"x;|\"; } }")]
    [InlineData("class A { void Run() { // a=1;|\n } }")]
    [InlineData("class A { string Name(int  a) => $\"{a}|\"; }")]
    [InlineData("class A { void Run() { int a=(1 ;| } }")]
    [InlineData("namespace  A;|\nclass  B { }")]
    public async Task WhatCompletesNothingStays(string typed) => Assert.Equal(typed, await FormatAsync(typed));

    private static async Task<string> FormatAsync(string marked)
    {
        int position = marked.IndexOf('|');
        var text = SourceText.From(marked.Remove(position, 1));
        using var workspace = new AdhocWorkspace();
        var document = workspace.AddProject("App", LanguageNames.CSharp).WithParseOptions(new CSharpParseOptions(LanguageVersion.Latest)).AddDocument("A.cs", text);
        var changes = await TypedFormatting.ChangesAsync(document, position, CancellationToken.None);
        int moved = position + changes.Sum(change => change.NewText!.Length - change.Span.Length);
        return text.WithChanges(changes).ToString().Insert(moved, "|");
    }
}
