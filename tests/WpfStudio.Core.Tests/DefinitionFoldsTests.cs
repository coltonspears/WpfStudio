using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class DefinitionFoldsTests
{
    [Fact]
    public void BodiesOfMembersFoldAndTypesStayOpen()
    {
        const string code = """
            using System;
            using System.Linq;

            namespace Shop
            {
                /// <summary>A class of orders.</summary>
                /// <remarks>Not a struct { }.</remarks>
                [Description("the class")]
                public sealed class Orders : IDisposable
                {
                    private readonly int[] _sizes =
                    {
                        1,
                        2
                    };
                    private int _count;

                    // A class { of its own
                    public T Find<T>(int id) where T : class
                    {
                        if (id > 0)
                        {
                            return null;
                        }
                        return default;
                    }

                    #region Prices
                    public decimal Total
                    {
                        get;
                        set;
                    }
                    #endregion

                    private record struct Line(int Number)
                    {
                        public override string ToString()
                        {
                            return "";
                        }
                    }

                    public void Dispose() {
                        _count = 0;
                    }
                }

                public enum State
                {
                    Open
                }
            }
            """;
        Assert.Equal(
        [
            "using System;", "/// <summary>A class of orders.</summary>", "private readonly int[] _sizes =", "public T Find<T>(int id) where T : class",
            "public decimal Total", "public override string ToString()", "public void Dispose() {"
        ], FirstLines(code, DefinitionFolds.OfCSharp(code, CSharpFolding.Find(code))));
    }

    [Fact]
    public void AFileScopedNamespaceAndTopLevelCodeAreRead()
    {
        const string code = """
            namespace Shop;

            internal static class Prices
            {
                public static decimal Of(int id)
                {
                    return id;
                }
            }
            """;
        Assert.Equal(["public static decimal Of(int id)"], FirstLines(code, DefinitionFolds.OfCSharp(code, CSharpFolding.Find(code))));
    }

    [Fact]
    public void TheChildrenOfTheRootFold()
    {
        // <Page> <Page.Resources> <Style/> </Page.Resources> <Grid> <Button/> </Grid> </Page>
        FoldRegion page = new(0, 100, "Page"), resources = new(10, 40, "Page.Resources"), style = new(15, 30, "Style"), grid = new(45, 90, "Grid"), button = new(50, 60, "Button");
        Assert.Equal([resources, grid], DefinitionFolds.OfXml([page, resources, style, grid, button]));
    }

    private static IEnumerable<string> FirstLines(string code, IReadOnlyList<FoldRegion> folds) => folds.Select(fold =>
    {
        var start = code.LastIndexOf('\n', Math.Max(0, fold.Start - 1)) + 1;
        var end = code.IndexOf('\n', start);
        return code[start..(end < 0 ? code.Length : end)].Trim();
    });
}
