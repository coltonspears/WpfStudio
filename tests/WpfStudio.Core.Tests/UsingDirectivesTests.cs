using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class UsingDirectivesTests
{
    [Theory]
    [InlineData("using System;\nusing WpfStudio.Core;\n\nclass A { }\n", "System.IO", "using System;\nusing System.IO;\nusing WpfStudio.Core;\n\nclass A { }\n")]
    [InlineData("using System;\nusing WpfStudio.Core;\n\nclass A { }\n", "Zeta", "using System;\nusing WpfStudio.Core;\nusing Zeta;\n\nclass A { }\n")]
    [InlineData("using Alpha;\nclass A { }\n", "System", "using System;\nusing Alpha;\nclass A { }\n")]
    [InlineData("namespace N;\n\nclass A { }\n", "System.IO", "using System.IO;\n\nnamespace N;\n\nclass A { }\n")]
    [InlineData("// A licence.\n// Two lines.\n\nnamespace N;\n", "System.IO", "// A licence.\n// Two lines.\n\nusing System.IO;\n\nnamespace N;\n")]
    [InlineData("global using System;\n\nclass A { }\n", "System.IO", "global using System;\nusing System.IO;\n\nclass A { }\n")]
    // A using in a method is a statement, and one for a type is not one for its namespace.
    [InlineData("class A { void M() { using Zeta; } }\n", "Zeta", "using Zeta;\n\nclass A { void M() { using Zeta; } }\n")]
    [InlineData("using static System.Math;\n\nclass A { }\n", "System", "using System;\n\nusing static System.Math;\n\nclass A { }\n")]
    // Not into an #if, nor above what must come first.
    [InlineData("using System;\n#if NET\nusing Windows.Foundation;\n#endif\nclass A { }\n", "System.IO", "using System;\nusing System.IO;\n#if NET\nusing Windows.Foundation;\n#endif\nclass A { }\n")]
    [InlineData("#if NET\nusing System.IO;\n#endif\nusing Zeta;\n", "System.IO", "#if NET\nusing System.IO;\n#endif\nusing System.IO;\nusing Zeta;\n")]
    [InlineData("#if NET\nusing Zeta;\n#endif\nclass A { }\n", "System.IO", "using System.IO;\n\n#if NET\nusing Zeta;\n#endif\nclass A { }\n")]
    [InlineData("// A licence.\n\n#define X\n\nclass A { }\n", "System.IO", "// A licence.\n\n#define X\n\nusing System.IO;\n\nclass A { }\n")]
    [InlineData("// A licence.\n\n// About A.\nclass A { }\n", "System.IO", "// A licence.\n\nusing System.IO;\n\n// About A.\nclass A { }\n")]
    public void AUsingGoesWhereItsNeighboursAre(string before, string space, string after)
    {
        var insertion = UsingDirectives.Insertion(before, space, "\n");
        Assert.NotNull(insertion);
        Assert.Equal(after, before.Insert(insertion.Value.Offset, insertion.Value.Text));
    }

    [Theory]
    [InlineData("using System.IO;\nclass A { }")]
    [InlineData("global using System.IO;\nclass A { }")]
    [InlineData("namespace N\n{\n    using System.IO;\n    class A { }\n}")]
    public void AUsingThatIsThereIsNotRepeated(string text) => Assert.Null(UsingDirectives.Insertion(text, "System.IO", "\n"));
}
