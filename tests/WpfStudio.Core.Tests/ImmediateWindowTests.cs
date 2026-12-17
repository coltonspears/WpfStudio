using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Core.Tests;

/// <summary>Reading Immediate window lines, and walking their history with Up and Down.</summary>
public sealed class ImmediateWindowTests
{
    [Theory]
    [InlineData("count", "count")]
    [InlineData("? order.Total", "order.Total")]
    [InlineData("items.Count;", "items.Count")]
    [InlineData("a == b", "a == b")]
    [InlineData("a != b", "a != b")]
    [InlineData("a <= b && c >= d", "a <= b && c >= d")]
    [InlineData("items.Where(x => x.Id == 3)", "items.Where(x => x.Id == 3)")]
    [InlineData("Find(id = 3)", "Find(id = 3)")]
    [InlineData("text == \"a = b\"", "text == \"a = b\"")]
    [InlineData("= 4", "= 4")]
    public void ExpressionsAreEvaluatedAsTyped(string line, string expression) =>
        Assert.Equal(new ImmediateCommand.Evaluate(expression), ImmediateCommand.Parse(line));

    [Theory]
    [InlineData("count = 3", "count", "3")]
    [InlineData("order.State = \"a = b\";", "order.State", "\"a = b\"")]
    [InlineData("items[i == 0 ? 1 : 2] = 9", "items[i == 0 ? 1 : 2]", "9")]
    [InlineData("count += 2", "count", "count + (2)")]
    [InlineData("flags |= 4", "flags", "flags | (4)")]
    [InlineData("bits <<= 1", "bits", "bits << (1)")]
    [InlineData("bits >>= 1", "bits", "bits >> (1)")]
    [InlineData("order . Total -= 5", "order . Total", "order . Total - (5)")]
    [InlineData("@this.count *= 2", "@this.count", "@this.count * (2)")]
    [InlineData("path = @\"C:\\a\"\"b\"", "path", "@\"C:\\a\"\"b\"")]
    public void AssignmentsAreSplitIntoTargetAndValue(string line, string target, string value) =>
        Assert.Equal(new ImmediateCommand.Assign(target, value), ImmediateCommand.Parse(line));

    // Rewritten, the target would be evaluated twice: once to read it and once to assign it.
    [Theory]
    [InlineData("GetObject().Count += 1")]
    [InlineData("items[i++] += 1")]
    [InlineData("items[0] += 1")]
    [InlineData("Next().Value <<= 1")]
    public void ACompoundAssignmentToATargetWithACallOrIndexIsEvaluatedAsTyped(string line) =>
        Assert.Equal(new ImmediateCommand.Evaluate(line), ImmediateCommand.Parse(line));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("?")]
    [InlineData(";;")]
    [InlineData(null)]
    public void BlankLinesAskForNothing(string? line) => Assert.IsType<ImmediateCommand.Nothing>(ImmediateCommand.Parse(line));

    [Theory]
    [InlineData("count = 3", true)]
    [InlineData("list.Clear()", true)]
    [InlineData("i++", true)]
    [InlineData("--i", true)]
    [InlineData("items[0] += 1", true)]
    [InlineData("order.Total", false)]
    [InlineData("a == b", false)]
    [InlineData("", false)]
    public void LinesThatCanChangeStateAreRecognised(string line, bool changes) => Assert.Equal(changes, ImmediateCommand.MayChangeState(line));

    [Fact]
    public void UpAndDownWalkTheHistoryAndKeepTheLineBeingTyped()
    {
        var history = new ImmediateHistory();
        Assert.Null(history.Previous("draft"));
        Assert.Null(history.Next());
        history.Add("first");
        history.Add("second");
        history.Add("second"); // A repeat of the newest is kept once.
        history.Add("  ");
        Assert.Equal(["first", "second"], history.Entries);
        Assert.Equal("second", history.Previous("half typed"));
        Assert.Equal("first", history.Previous("second"));
        Assert.Null(history.Previous("first")); // The oldest stays shown.
        Assert.Equal("second", history.Next());
        Assert.Equal("half typed", history.Next());
        Assert.Null(history.Next());
        history.Add("third");
        Assert.Equal("third", history.Previous(""));
        history.Clear();
        Assert.Empty(history.Entries);
        Assert.Null(history.Previous(""));
    }

    [Fact]
    public void TheHistoryKeepsTheNewestEntries()
    {
        var history = new ImmediateHistory(capacity: 3);
        foreach (var line in new[] { "a", "b", "c", "d" }) history.Add(line);
        Assert.Equal(["b", "c", "d"], history.Entries);
    }
}
