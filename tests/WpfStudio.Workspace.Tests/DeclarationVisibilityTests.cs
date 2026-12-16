using Microsoft.CodeAnalysis.CSharp;

namespace WpfStudio.Workspace.Tests;

public sealed class DeclarationVisibilityTests
{
    [Theory]
    [InlineData("class", "private int _count;", false)]
    [InlineData("class", "string Describe(int count) => \"\";", false)]
    [InlineData("class", "private sealed class Entry { public int Value; }", false)]
    [InlineData("class", "public int Count => 0;", true)]
    [InlineData("class", "private protected int Count => 0;", true)]
    // Still being written: it may become anything.
    [InlineData("class", "public voi", true)]
    // It takes the public default constructor away.
    [InlineData("class", "private Store() { }", true)]
    [InlineData("class", "void System.IDisposable.Dispose() { }", true)]
    // A public constant may be computed from these.
    [InlineData("class", "private const int Limit = 1;", true)]
    [InlineData("class", "private static class Limits { public const int Most = 1; }", true)]
    [InlineData("class", "private enum State { Open }", true)]
    // A source generator may make something public of these.
    [InlineData("class", "[System.Obsolete] private int _count;", true)]
    [InlineData("partial class", "private int _count;", true)]
    // A struct's fields decide whether others have to assign it, and whether it may be used in unmanaged code.
    [InlineData("struct", "private int _count;", true)]
    [InlineData("record", "private int _count;", true)]
    public void ADeclarationIsSeenByOtherProjectsUnlessOnlyItsClassCanUseIt(string kind, string added, bool seen)
    {
        string Source(string member) => $"public {kind} Store\n{{\n    {member}\n    public void Save() {{ }}\n}}\n";
        Assert.Equal(seen, IsSeen(Source(""), Source(added)));
        // Taking it away again counts just the same.
        Assert.Equal(seen, IsSeen(Source(added), Source("")));
    }

    [Theory]
    [InlineData("private const int Limit = 1; public const int Size = Limit;", "private const int Limit = 2; public const int Size = Limit;", true)]
    [InlineData("private int _count; public int Count => _count;", "private long _count; public int Count => (int)_count;", false)]
    [InlineData("public int Count() => 0;", "public int Count() => 1;", false)]
    [InlineData("public int Count() => 0;", "public long Count() => 0;", true)]
    public void AChangedMemberCountsByWhatOthersSeeOfIt(string before, string after, bool seen) =>
        Assert.Equal(seen, IsSeen($"public class Store {{ {before} }}", $"public class Store {{ {after} }}"));

    private static bool IsSeen(string before, string after) =>
        DeclarationVisibility.IsSeenByOtherProjects(CSharpSyntaxTree.ParseText(before).GetRoot(), CSharpSyntaxTree.ParseText(after).GetRoot());
}
