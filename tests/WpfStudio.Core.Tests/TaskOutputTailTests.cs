using System.Text;
using WpfStudio.Core.Tasks;

namespace WpfStudio.Core.Tests;

public sealed class TaskOutputTailTests
{
    [Fact]
    public void KeepsTheNewestPlainLinesAndCountsAll()
    {
        var tail = new TaskOutputTail(capacity: 3);
        tail.Write(Encoding.UTF8.GetBytes("\u001b[32mone\u001b[0m\r\ntwo\nthr"));
        Assert.Equal(["one", "two"], tail.Last(10));
        tail.Write(Encoding.UTF8.GetBytes("ee\nfour\nfive\n"));
        Assert.Equal(5, tail.Total);
        Assert.Equal(["three", "four", "five"], tail.Last(10));
        Assert.Equal(["five"], tail.Last(1));
        Assert.Empty(tail.Last(0));
    }

    [Fact]
    public void TheLastLineWithoutALineBreakIsKeptWhenTheOutputEnds()
    {
        var tail = new TaskOutputTail();
        tail.Write(Encoding.UTF8.GetBytes("Build started\r\n\u001b[31mApp.cs(3,5): error CS1002: ; expected\u001b[0m"));
        Assert.Equal(["Build started"], tail.Last(10));

        tail.Flush();
        Assert.Equal(["Build started", "App.cs(3,5): error CS1002: ; expected"], tail.Last(10));
        tail.Flush();
        Assert.Equal(2, tail.Total);

        // Output that is nothing but one unfinished line.
        var only = new TaskOutputTail();
        only.Write(Encoding.UTF8.GetBytes("Done in 1.2 s"));
        Assert.Empty(only.Last(10));
        only.Flush();
        Assert.Equal(["Done in 1.2 s"], only.Last(10));
    }

    [Fact]
    public async Task IsReadWhileItIsWritten()
    {
        var tail = new TaskOutputTail(capacity: 50);
        var writer = Task.Run(() =>
        {
            for (int i = 0; i < 2000; i++) tail.Add("line " + i);
        });
        while (!writer.IsCompleted) Assert.True(tail.Last(50).Count <= 50);
        await writer;
        Assert.Equal(2000, tail.Total);
        Assert.Equal("line 1999", tail.Last(1)[0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => new TaskOutputTail(0));
    }
}
