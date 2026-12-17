using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

/// <summary>Moves, copies and deletes carried out on a real temporary folder: nothing replaced, nothing outside the workspace, nothing half done.</summary>
public sealed class FileTransferTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-Transfers-").FullName;
    private string Solution => Path.Combine(_root, "Shop");
    private string At(params string[] parts) => Path.Combine([Solution, .. parts]);
    private WorkspaceBoundary Boundary => new([Solution, At("Shop.App")]);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string text, params string[] parts)
    {
        var path = At(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void RenamingAViewOnDiskTakesItsCodeBehindAlong()
    {
        var view = Write("<UserControl />", "Shop.App", "Views", "CustomerView.xaml");
        Write("partial class CustomerView { }", "Shop.App", "Views", "CustomerView.xaml.cs");

        var done = FileTransfers.Apply(FileMoves.Rename(view, "ClientView.xaml", false, FileProbe.Disk), copy: false, Boundary);

        Assert.Equal(2, done.Count);
        Assert.Equal(["ClientView.xaml", "ClientView.xaml.cs"], Directory.EnumerateFiles(At("Shop.App", "Views")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("partial class CustomerView { }", File.ReadAllText(At("Shop.App", "Views", "ClientView.xaml.cs")));
    }

    [Fact]
    public void AMovePlanWithAClashIsRefusedAndKeepBothNamesTheArrivalLikeWindows()
    {
        var order = Write("class Order {}", "Shop.App", "Order.cs");
        var existing = Write("class Other {}", "Shop.App", "Models", "Order.cs");

        var plan = FileMoves.Transfer([order], At("Shop.App", "Models"), copy: false, FileProbe.Disk);
        Assert.Single(plan.Clashes);
        Assert.Throws<IOException>(() => FileTransfers.Apply(plan, copy: false, Boundary));
        Assert.True(File.Exists(order));
        Assert.Equal("class Other {}", File.ReadAllText(existing));

        var keepBoth = FileMoves.Transfer([order], At("Shop.App", "Models"), copy: false, FileProbe.Disk, keepBoth: true);
        Assert.Empty(keepBoth.Clashes);
        FileTransfers.Apply(keepBoth, copy: false, Boundary);
        Assert.Equal("class Order {}", File.ReadAllText(At("Shop.App", "Models", "Order - Copy.cs")));
        Assert.Equal("class Other {}", File.ReadAllText(existing));
        Assert.False(File.Exists(order));
    }

    [Fact]
    public void KeepBothNamesACompanionLikeItsOwner()
    {
        var disk = FileProbe.Of([At("Page.xaml"), At("Page.xaml.cs"), At("Views", "Page.xaml")]);
        var plan = FileMoves.Transfer([At("Page.xaml")], At("Views"), copy: true, disk, keepBoth: true);
        Assert.Equal([At("Views", "Page - Copy.xaml"), At("Views", "Page - Copy.xaml.cs")], plan.Moves.Select(move => move.Destination));
        Assert.Empty(plan.Clashes);
    }

    [Fact]
    public void CopyingAFolderLeavesItsBuildOutputBehind()
    {
        Write("class A {}", "Shop.App", "Feature", "A.cs");
        Write("binary", "Shop.App", "Feature", "bin", "A.dll");
        Write("class B {}", "Shop.App", "Feature", "Inner", "B.cs");

        FileTransfers.Apply(FileMoves.Duplicate(At("Shop.App", "Feature"), FileProbe.Disk), copy: true, Boundary);

        Assert.True(File.Exists(At("Shop.App", "Feature - Copy", "A.cs")));
        Assert.True(File.Exists(At("Shop.App", "Feature - Copy", "Inner", "B.cs")));
        Assert.False(Directory.Exists(At("Shop.App", "Feature - Copy", "bin")));
        Assert.True(File.Exists(At("Shop.App", "Feature", "A.cs")));
    }

    [Fact]
    public void WhatArrivesIsKnownBeforeAnythingMovesAndLeavesBuildOutputOut()
    {
        Write("class A {}", "Shop.App", "Feature", "A.cs");
        Write("binary", "Shop.App", "Feature", "bin", "A.dll");
        Write("class B {}", "Shop.App", "Feature", "Inner", "B.cs");
        var order = Write("class Order {}", "Shop.App", "Order.cs");
        var plan = FileMoves.Transfer([At("Shop.App", "Feature"), order], At("Shop.App", "Archive"), copy: false, FileProbe.Disk);
        Directory.CreateDirectory(At("Shop.App", "Archive"));

        var arriving = FileTransfers.Arriving(plan);

        Assert.Equal([At("Shop.App", "Archive", "Feature", "A.cs"), At("Shop.App", "Archive", "Feature", "Inner", "B.cs"), At("Shop.App", "Archive", "Order.cs")], arriving.Order(StringComparer.Ordinal));
        Assert.True(File.Exists(order));
        Assert.False(Directory.Exists(At("Shop.App", "Archive", "Feature")));
    }

    [Fact]
    public void ATransferThatALaterStepFailsIsPutBack()
    {
        var order = Write("class Order {}", "Shop.App", "Order.cs");
        Write("class A {}", "Shop.App", "Feature", "A.cs");
        Directory.CreateDirectory(At("Shop.App", "Archive"));
        var copies = FileTransfers.Apply(FileMoves.Transfer([order, At("Shop.App", "Feature")], At("Shop.App", "Archive"), copy: true, FileProbe.Disk), copy: true, Boundary);
        Assert.Empty(FileTransfers.Revert(copies, copy: true));
        Assert.Empty(Directory.EnumerateFileSystemEntries(At("Shop.App", "Archive")));
        Assert.True(File.Exists(order));

        var moves = FileTransfers.Apply(FileMoves.Transfer([order], At("Shop.App", "Archive"), copy: false, FileProbe.Disk), copy: false, Boundary);
        Assert.Empty(FileTransfers.Revert(moves, copy: false));
        Assert.True(File.Exists(order));
        Assert.False(File.Exists(At("Shop.App", "Archive", "Order.cs")));
    }

    [Fact]
    public void AFolderCopyThatFailsPartWayLeavesNoHalfCopyBehind()
    {
        Write("class A {}", "Shop.App", "Feature", "A.cs");
        Write("class B {}", "Shop.App", "Feature", "Inner", "B.cs");
        // A link to a file that is gone cannot be read, so the copy fails after the folder and some files were made.
        File.CreateSymbolicLink(At("Shop.App", "Feature", "Inner", "Z.cs"), At("Shop.App", "Missing.cs"));

        Assert.ThrowsAny<IOException>(() => FileTransfers.Apply(FileMoves.Duplicate(At("Shop.App", "Feature"), FileProbe.Disk), copy: true, Boundary));

        Assert.False(Directory.Exists(At("Shop.App", "Feature - Copy")));
        Assert.True(File.Exists(At("Shop.App", "Feature", "Inner", "B.cs")));
    }

    [Fact]
    public void NothingIsWrittenOutsideTheWorkspaceButACopyMayReadFromAnywhere()
    {
        var outside = Path.Combine(_root, "Downloads", "logo.png");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "png");
        Directory.CreateDirectory(At("Shop.App", "Assets"));

        FileTransfers.Apply(FileMoves.Transfer([outside], At("Shop.App", "Assets"), copy: true, FileProbe.Disk), copy: true, Boundary);
        Assert.True(File.Exists(At("Shop.App", "Assets", "logo.png")));
        Assert.True(File.Exists(outside));

        // Moving from outside would remove a file the workspace does not own; writing outside is never allowed.
        Assert.Throws<InvalidOperationException>(() => FileTransfers.Apply(FileMoves.Transfer([outside], At("Shop.App"), copy: false, FileProbe.Disk), copy: false, Boundary));
        var inside = Write("x", "Shop.App", "a.txt");
        Assert.Throws<InvalidOperationException>(() => FileTransfers.Apply(FileMoves.Transfer([inside], Path.Combine(_root, "Downloads"), copy: true, FileProbe.Disk), copy: true, Boundary));
        Assert.False(File.Exists(Path.Combine(_root, "Downloads", "a.txt")));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void AProjectFolderIsNeverMovedOrRenamedAsAnItem()
    {
        Write("<Project />", "Shop.App", "Shop.App.csproj");
        var plan = FileMoves.Rename(At("Shop.App"), "Shop.Client", isDirectory: true, FileProbe.Disk);
        Assert.Throws<InvalidOperationException>(() => FileTransfers.Apply(plan, copy: false, Boundary));
        Assert.True(Directory.Exists(At("Shop.App")));
    }

    [Fact]
    public void AFailedStepUndoesTheStepsBeforeIt()
    {
        var first = Write("1", "Shop.App", "One.cs");
        var second = Write("2", "Shop.App", "Two.cs");
        Directory.CreateDirectory(At("Shop.App", "Target"));
        // The second destination appears after planning, as another program might create it.
        var plan = FileMoves.Transfer([first, second], At("Shop.App", "Target"), copy: false, FileProbe.Disk);
        Write("taken", "Shop.App", "Target", "Two.cs");

        Assert.Throws<IOException>(() => FileTransfers.Apply(plan, copy: false, Boundary));
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(second));
        Assert.False(File.Exists(At("Shop.App", "Target", "One.cs")));
        Assert.Equal("taken", File.ReadAllText(At("Shop.App", "Target", "Two.cs")));
    }

    [Fact]
    public void AChangeOfCaseAloneRenamesAFolder()
    {
        Write("x", "Shop.App", "views", "A.cs");
        FileTransfers.Apply(FileMoves.Rename(At("Shop.App", "views"), "Views", true, FileProbe.Disk), copy: false, Boundary);
        Assert.Equal("Views", Path.GetFileName(Directory.EnumerateDirectories(At("Shop.App")).Single()));
        Assert.True(File.Exists(At("Shop.App", "Views", "A.cs")));
    }

    [Fact]
    public void NewFilesAndFoldersNeverReplaceWhatIsThere()
    {
        var existing = Write("keep", "Shop.App", "Notes.txt");
        Assert.Throws<IOException>(() => FileTransfers.CreateFile(existing, "", Boundary));
        Assert.Equal("keep", File.ReadAllText(existing));
        Assert.Throws<IOException>(() => FileTransfers.CreateFolder(existing, Boundary));
        Assert.Throws<InvalidOperationException>(() => FileTransfers.CreateFile(At("Shop.App", "obj", "x.cs"), "", Boundary));

        FileTransfers.CreateFile(At("Shop.App", "New.cs"), "class New {}", Boundary);
        Assert.Equal("class New {}", File.ReadAllText(At("Shop.App", "New.cs")));
        FileTransfers.CreateFolder(At("Shop.App", "Models"), Boundary);
        Assert.True(Directory.Exists(At("Shop.App", "Models")));
    }

    [Fact]
    public void ADeleteNamesWhatGoesAndTakesCompanionsAlong()
    {
        var disk = FileProbe.Of([At("Views", "OrderView.xaml"), At("Views", "OrderView.xaml.cs"), At("Models", "Order.cs"), At("Models", "Line.cs"), At("Models", "Deep", "Tax.cs"), At("Readme.md")]);

        var view = FileMoves.Deletion([At("Views", "OrderView.xaml")], disk);
        Assert.Equal([At("Views", "OrderView.xaml"), At("Views", "OrderView.xaml.cs")], view.Paths);
        Assert.Equal("Delete OrderView.xaml and OrderView.xaml.cs?", view.Question);
        Assert.Equal(2, view.FileCount);

        var folder = FileMoves.Deletion([At("Models"), At("Models", "Order.cs")], disk);
        Assert.Equal([At("Models")], folder.Paths);
        Assert.Equal(3, folder.FileCount);
        Assert.Equal("Delete the folder Models and the 3 files in it?", folder.Question);

        Assert.Equal("Delete Readme.md?", FileMoves.Deletion([At("Readme.md")], disk).Question);
        Assert.Equal("Delete these 3 items (5 files in all)? Models, OrderView.xaml, OrderView.xaml.cs.", FileMoves.Deletion([At("Models"), At("Views", "OrderView.xaml")], disk).Question);
        Assert.Equal("Gone.cs no longer exists.", FileMoves.Deletion([At("Gone.cs")], disk).Problem);
    }
}
