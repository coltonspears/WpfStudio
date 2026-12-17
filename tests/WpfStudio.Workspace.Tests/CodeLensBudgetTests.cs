namespace WpfStudio.Workspace.Tests;

/// <summary>When CodeLens searches again for a declaration whose last search ran out of the counting budget.</summary>
public sealed class CodeLensBudgetTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(12);

    [Fact]
    public void ADeclarationThatNeverRanOutIsSearchedForWhateverTimeIsLeft()
    {
        Assert.True(WorkspaceEngine.SearchAgain(null, touched: false, Budget));
        Assert.True(WorkspaceEngine.SearchAgain(null, touched: false, TimeSpan.FromMilliseconds(10)));
    }

    [Fact]
    public void OneThatRanOutWithTheWholeBudgetWaitsForAnEditThatTouchesItsName()
    {
        // No edit: the same search with the same time ends the same way.
        Assert.False(WorkspaceEngine.SearchAgain(Budget, touched: false, Budget));
        Assert.False(WorkspaceEngine.SearchAgain(TimeSpan.FromSeconds(11), touched: false, Budget - TimeSpan.FromSeconds(0.5)));
        // An edit that uses its name searches again, as it would for a counted declaration.
        Assert.True(WorkspaceEngine.SearchAgain(Budget, touched: true, Budget));
    }

    [Fact]
    public void OneThatRanOutAfterOthersUsedMostOfTheBudgetIsGivenMoreTime()
    {
        // Cut off after 4 s because the declarations before it used 8 s: a fresh budget is a real chance.
        Assert.True(WorkspaceEngine.SearchAgain(TimeSpan.FromSeconds(4), touched: false, Budget));
        Assert.True(WorkspaceEngine.SearchAgain(TimeSpan.FromSeconds(7.5), touched: false, TimeSpan.FromSeconds(11)));
        // But not when this pass leaves it no more than it had.
        Assert.False(WorkspaceEngine.SearchAgain(TimeSpan.FromSeconds(4), touched: false, TimeSpan.FromSeconds(4.5)));
    }
}
