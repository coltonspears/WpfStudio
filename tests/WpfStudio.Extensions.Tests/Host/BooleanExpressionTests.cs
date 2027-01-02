using Microsoft.VisualStudio.Shell;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The expressions in rules of UI contexts.
/// </summary>
public sealed class BooleanExpressionTests
{
    [Theory]
    [InlineData("Yes", true)]
    [InlineData("No", false)]
    [InlineData("!No", true)]
    [InlineData("Yes & No", false)]
    [InlineData("Yes | No", true)]
    [InlineData("No | Yes & Yes", true)]
    [InlineData("(No | Yes) & No", false)]
    [InlineData("!(No | Yes)", false)]
    [InlineData("Yes && !No || No", true)]
    [InlineData("No & (Yes | Yes)", false)]
    [InlineData("(Yes", false)]
    [InlineData("Yes)", false)]
    [InlineData("", false)]
    public void ExpressionHolds(string text, bool holds) => Assert.Equal(holds, BooleanExpression.Holds(text, name => name == "Yes"));
}
