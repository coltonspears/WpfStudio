using System.Runtime.CompilerServices;

namespace WpfStudio.Core.Text;

/// <summary>
/// <see cref="CSharpFolding.Find"/> remembered for the text it read. An editor hands its folding and its sticky scroll the same
/// string until the next edit, so the second to ask gets the first one's answer; a result lives as long as its text does.
/// </summary>
public static class CSharpFoldingCache
{
    private static readonly ConditionalWeakTable<string, IReadOnlyList<FoldRegion>> Results = new();

    public static IReadOnlyList<FoldRegion> Find(string text) => Results.GetValue(text, CSharpFolding.Find);
}
