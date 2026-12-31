using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

/// <summary>What a rename, move, copy or duplicate would do, and where Solution Explorer refuses to act at all.</summary>
public sealed class FileMoveTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "WpfStudio-Moves", "Shop");
    private static string At(params string[] parts) => Path.Combine([Root, .. parts]);
    private static FileProbe Disk(params string[] files) => FileProbe.Of(files);
    private static (string, string)[] Pairs(FileMovePlan plan) => plan.Moves.Select(move => (move.Source, move.Destination)).ToArray();

    [Fact]
    public void RenamingAViewTakesItsCodeBehindAlong()
    {
        var disk = Disk(At("Views", "CustomerView.xaml"), At("Views", "CustomerView.xaml.cs"), At("Views", "CustomerViewModel.cs"), At("Views", "CustomerView.Extra.cs"));
        var plan = FileMoves.Rename(At("Views", "CustomerView.xaml"), "ClientView.xaml", isDirectory: false, disk);

        Assert.Null(plan.Problem);
        Assert.Equal([(At("Views", "CustomerView.xaml"), At("Views", "ClientView.xaml")), (At("Views", "CustomerView.xaml.cs"), At("Views", "ClientView.xaml.cs"))], Pairs(plan));
    }

    [Fact]
    public void ResourcesTakeTheirDesignerFileAndPartialClassFilesStayWhereTheyAre()
    {
        var disk = Disk(At("Resources.resx"), At("Resources.Designer.cs"), At("Shell.cs"), At("Shell.Tools.cs"), At("Shell.cs.bak"));
        Assert.Equal([At("Resources.Designer.cs")], FileMoves.Companions(At("Resources.resx"), disk));
        Assert.Empty(FileMoves.Companions(At("Shell.cs"), disk));
        Assert.Equal([(At("Resources.resx"), At("Strings.resx")), (At("Resources.Designer.cs"), At("Strings.Designer.cs"))],
            Pairs(FileMoves.Rename(At("Resources.resx"), "Strings.resx", false, disk)));
    }

    [Fact]
    public void ARenameThatChangesTheKindOfFileLeavesTheCompanionAlone()
    {
        var disk = Disk(At("Page.xaml"), At("Page.xaml.cs"));
        Assert.Equal([(At("Page.xaml"), At("Page.txt"))], Pairs(FileMoves.Rename(At("Page.xaml"), "Page.txt", false, disk)));
    }

    [Fact]
    public void ARenameNeverReplacesAnotherFile()
    {
        var disk = Disk(At("Customer.cs"), At("Client.cs"), At("View.xaml"), At("View.xaml.cs"), At("Other.xaml.cs"));
        Assert.Equal("Client.cs already exists in this folder. Choose another name.", FileMoves.Rename(At("Customer.cs"), "Client.cs", false, disk).Problem);
        // The companion's new name is taken, though the view's own is free.
        Assert.Equal("Other.xaml.cs already exists in this folder. Choose another name.", FileMoves.Rename(At("View.xaml"), "Other.xaml", false, disk).Problem);
        Assert.Equal("The name is unchanged.", FileMoves.Rename(At("Customer.cs"), "Customer.cs", false, disk).Problem);
        Assert.Equal("A name cannot contain ?", FileMoves.Rename(At("Customer.cs"), "Who?.cs", false, disk).Problem);
        Assert.Contains("kept for build output", FileMoves.Rename(At("Views"), "obj", true, FileProbe.Of([], [At("Views")])).Problem);
    }

    [Fact]
    public void AChangeOfLetterCaseAloneIsARenameAndNotAClash()
    {
        // As on Windows, where customer.cs and Customer.cs are one file.
        var windows = new FileProbe(path => path.Equals(At("customer.cs"), StringComparison.OrdinalIgnoreCase), _ => false, _ => [At("customer.cs")]);
        var plan = FileMoves.Rename(At("customer.cs"), "Customer.cs", false, windows);
        Assert.Null(plan.Problem);
        Assert.Equal([(At("customer.cs"), At("Customer.cs"))], Pairs(plan));
    }

    [Fact]
    public void MovingFilesToAnotherFolderReportsWhatIsThereAlready()
    {
        var disk = Disk(At("Views", "CustomerView.xaml"), At("Views", "CustomerView.xaml.cs"), At("Views", "Order.cs"), At("Archive", "Order.cs"));
        var plan = FileMoves.Transfer([At("Views", "CustomerView.xaml"), At("Views", "Order.cs")], At("Archive"), copy: false, disk);

        Assert.Null(plan.Problem);
        Assert.Equal([(At("Views", "CustomerView.xaml"), At("Archive", "CustomerView.xaml")), (At("Views", "CustomerView.xaml.cs"), At("Archive", "CustomerView.xaml.cs")),
            (At("Views", "Order.cs"), At("Archive", "Order.cs"))], Pairs(plan));
        Assert.Equal([At("Archive", "Order.cs")], plan.Clashes.Select(clash => clash.Destination));
    }

    [Fact]
    public void ACompanionSelectedWithItsOwnerMovesOnce()
    {
        var disk = Disk(At("View.xaml"), At("View.xaml.cs"), At("Target", "keep.txt"));
        var plan = FileMoves.Transfer([At("View.xaml.cs"), At("View.xaml")], At("Target"), false, disk);
        Assert.Equal(2, plan.Moves.Count);
        Assert.Equal(2, plan.Moves.Select(move => move.Source).Distinct().Count());
    }

    [Fact]
    public void ACopyOfAViewSelectedWithItsCodeBehindKeepsThePair()
    {
        (string, string)[] pair = [(At("View.xaml"), At("View - Copy.xaml")), (At("View.xaml.cs"), At("View - Copy.xaml.cs"))];
        Assert.Equal(pair, Pairs(FileMoves.Transfer([At("View.xaml.cs"), At("View.xaml")], At(), copy: true, Disk(At("View.xaml"), At("View.xaml.cs")))));

        // Only the window's name is taken in the other folder; both arrive under the same new one.
        var taken = Disk(At("View.xaml"), At("View.xaml.cs"), At("Target", "View.xaml"));
        Assert.Equal([(At("View.xaml"), At("Target", "View - Copy.xaml")), (At("View.xaml.cs"), At("Target", "View - Copy.xaml.cs"))],
            Pairs(FileMoves.Transfer([At("View.xaml"), At("View.xaml.cs")], At("Target"), copy: false, taken, keepBoth: true)));
    }

    [Fact]
    public void MovingToWhereAFileAlreadyIsDoesNothingAndCopyingThereDuplicates()
    {
        var disk = Disk(At("Models", "Customer.cs"), At("Models", "Customer - Copy.cs"));
        Assert.Equal("Customer.cs is already in this folder.", FileMoves.Transfer([At("Models", "Customer.cs")], At("Models"), copy: false, disk).Problem);

        var copy = FileMoves.Transfer([At("Models", "Customer.cs")], At("Models"), copy: true, disk);
        Assert.Equal([(At("Models", "Customer.cs"), At("Models", "Customer - Copy (2).cs"))], Pairs(copy));
        Assert.Empty(copy.Clashes);
    }

    [Fact]
    public void ADuplicateOfAViewKeepsItsCodeBehindPairedWithIt()
    {
        var disk = Disk(At("View.xaml"), At("View.xaml.cs"));
        Assert.Equal([(At("View.xaml"), At("View - Copy.xaml")), (At("View.xaml.cs"), At("View - Copy.xaml.cs"))], Pairs(FileMoves.Duplicate(At("View.xaml"), disk)));
        Assert.Equal("appsettings.Development - Copy.json", FileMoves.CopyName("appsettings.Development.json", 1));
        Assert.Equal("Views - Copy (3)", FileMoves.CopyName("Views", 3, isDirectory: true));
        Assert.Equal("Gone.cs no longer exists.", FileMoves.Duplicate(At("Gone.cs"), disk).Problem);
    }

    [Fact]
    public void AFolderMovesAsAWholeAndNeverIntoItselfOrOntoAnother()
    {
        var disk = FileProbe.Of([At("Views", "Orders", "OrderView.xaml"), At("Views", "Main.xaml"), At("Archive", "Views", "Old.xaml")], [At("Empty")]);
        var plan = FileMoves.Transfer([At("Views", "Orders"), At("Views", "Orders", "OrderView.xaml")], At("Empty"), false, disk);
        var move = Assert.Single(plan.Moves);
        Assert.True(move.IsDirectory);
        Assert.Equal((At("Views", "Orders"), At("Empty", "Orders")), (move.Source, move.Destination));

        Assert.Equal("Views cannot be moved into itself.", FileMoves.Transfer([At("Views")], At("Views", "Orders"), false, disk).Problem);
        Assert.Equal("Views cannot be copied into itself.", FileMoves.Transfer([At("Views")], At("Views"), true, disk).Problem);
        Assert.Contains("Folders are not merged", FileMoves.Transfer([At("Views")], At("Archive"), false, disk).Problem);
        Assert.Contains("Two of the selected items are named Main.xaml", FileMoves.Transfer([At("Views", "Main.xaml"), At("Archive", "Main.xaml")], At("Empty"),
            false, FileProbe.Of([At("Views", "Main.xaml"), At("Archive", "Main.xaml")], [At("Empty")])).Problem);
    }

    [Fact]
    public void OpenFilesAreFollowedThroughARenameAndThroughAMovedFolder()
    {
        FileMove[] moves = [new(At("Models", "Customer.cs"), At("Models", "Client.cs"), false), new(At("Views"), At("Screens"), true)];
        Assert.Equal(At("Models", "Client.cs"), FileMoves.Follow(At("Models", "Customer.cs"), moves));
        Assert.Equal(At("Screens", "Orders", "OrderView.xaml"), FileMoves.Follow(At("Views", "Orders", "OrderView.xaml"), moves));
        Assert.Null(FileMoves.Follow(At("Models", "Order.cs"), moves));
        Assert.Null(FileMoves.Follow(At("ViewsOther", "A.cs"), moves));
    }

    [Fact]
    public void NothingOutsideTheWorkspaceFoldersIsEverTouched()
    {
        var solution = Path.Combine(Path.GetTempPath(), "WpfStudio-Boundary", "Shop");
        var external = Path.Combine(Path.GetTempPath(), "WpfStudio-Boundary", "Shared", "Shared.Core");
        var boundary = new WorkspaceBoundary([solution, Path.Combine(solution, "Shop.App"), external, null, ""], _ => null);

        Assert.Null(boundary.Problem(Path.Combine(solution, "Shop.App", "Views", "Main.xaml")));
        Assert.Null(boundary.Problem(Path.Combine(solution, "notes.md")));
        Assert.Null(boundary.Problem(Path.Combine(external, "Model.cs")));
        Assert.True(boundary.Contains(solution));
        Assert.True(boundary.IsRoot(Path.Combine(solution, "Shop.App") + Path.DirectorySeparatorChar));
        Assert.False(boundary.IsRoot(Path.Combine(solution, "Shop.App", "Views")));
        Assert.Equal("Shop.App is a project or solution folder.", boundary.FixedProblem(Path.Combine(solution, "Shop.App")));
        Assert.Equal("Shared holds the project folder Shared.Core.", boundary.FixedProblem(Path.GetDirectoryName(external)!));
        Assert.Null(boundary.FixedProblem(Path.Combine(solution, "Shop.App", "Views")));

        Assert.Contains("outside the solution's folders", boundary.Problem(Path.Combine(solution, "..", "Other", "a.cs")));
        Assert.Contains("outside the solution's folders", boundary.Problem(Path.Combine(Path.GetTempPath(), "WpfStudio-Boundary", "ShopExtra", "a.cs")));
        Assert.Contains("outside the solution's folders", boundary.Problem(Path.Combine(solution, "Shop.App", "..", "..", "..", "passwd")));
        Assert.Contains("outside the solution's folders", boundary.Problem(Path.GetDirectoryName(external)!));
        Assert.Throws<InvalidOperationException>(() => boundary.Require(Path.GetTempPath()));
    }

    [Theory]
    [InlineData("bin")]
    [InlineData("obj")]
    [InlineData(".git")]
    [InlineData(".vs")]
    public void BuildOutputAndToolFoldersAreNeverTargets(string folder)
    {
        var solution = Path.Combine(Path.GetTempPath(), "WpfStudio-Boundary", "Shop");
        var boundary = new WorkspaceBoundary([solution], _ => null);
        Assert.Contains($"is in the {folder} folder", boundary.Problem(Path.Combine(solution, "Shop.App", folder, "Debug", "a.cs")));
        Assert.Contains($"is in the {folder} folder", boundary.Problem(Path.Combine(solution, folder)));
        // A workspace that itself lives under such a name is still a workspace.
        var nested = new WorkspaceBoundary([Path.Combine(solution, folder, "Sample")], _ => null);
        Assert.Null(nested.Problem(Path.Combine(solution, folder, "Sample", "a.cs")));
    }

    [Fact]
    public void AFolderThatIsALinkToAnotherPlaceIsNotFollowed()
    {
        var root = Directory.CreateTempSubdirectory("WpfStudio-Links-").FullName;
        try
        {
            var solution = Path.Combine(root, "Shop");
            var elsewhere = Path.Combine(root, "Elsewhere");
            Directory.CreateDirectory(Path.Combine(solution, "Real"));
            Directory.CreateDirectory(elsewhere);
            var link = Path.Combine(solution, "Linked");
            try { Directory.CreateSymbolicLink(link, elsewhere); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return; } // Windows without the privilege to create links.
            var boundary = new WorkspaceBoundary([solution]);

            Assert.Null(boundary.Problem(Path.Combine(solution, "Real", "a.cs")));
            Assert.Contains("Linked is a link to another folder", boundary.Problem(Path.Combine(link, "a.cs")));
            Assert.Contains("Linked is a link to another folder", boundary.Problem(link));
        }
        finally
        {
            // The link first, so that deleting the tree cannot reach through it.
            var link = Path.Combine(root, "Shop", "Linked");
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(root, recursive: true);
        }
    }
}
