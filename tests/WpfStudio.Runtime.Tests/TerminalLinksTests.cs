using WpfStudio.Runtime.Terminal;

namespace WpfStudio.Runtime.Tests;

/// <summary>Which paths in a program's output are taken for files.</summary>
public sealed class TerminalLinksTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("WpfStudio.TerminalLinks.");

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void PathsAreLookedForInEachFolder()
    {
        var shell = _root.CreateSubdirectory("shell").FullName;
        var solution = _root.CreateSubdirectory("solution").FullName;
        Directory.CreateDirectory(Path.Combine(solution, "src"));
        var order = Path.Combine(solution, "src", "Order.cs");
        File.WriteAllText(order, "");
        string[] folders = [shell, solution];

        Assert.Equal(order, TerminalLinks.Resolve(order, folders));
        Assert.Equal(order, TerminalLinks.Resolve("src/Order.cs", folders));
        Assert.Equal(order, TerminalLinks.Resolve(@"..\solution\src\Order.cs", folders));
        // The two sides of a difference, as Git names them.
        Assert.Equal(order, TerminalLinks.Resolve("a/src/Order.cs", folders));
        Assert.Equal(order, TerminalLinks.Resolve("b/src/Order.cs", folders));
        Assert.Null(TerminalLinks.Resolve("src/Prices.cs", folders));
        Assert.Null(TerminalLinks.Resolve("System.String", folders));
    }

    [Theory]
    [InlineData(@"\\server\share\file.txt")]
    [InlineData("//server/share/file.txt")]
    [InlineData(@"\\.\pipe\name.txt")]
    [InlineData(@"C:\\server\file.txt")]
    [InlineData("/etc/file.txt")]
    [InlineData("C:file.txt")]
    [InlineData("a\0b.txt")]
    [InlineData("")]
    public void WhatCouldReachAServerOrADeviceIsNotAskedFor(string path) => Assert.Null(TerminalLinks.Resolve(path, [_root.FullName]));
}
